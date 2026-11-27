using System.Diagnostics;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Sockets;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Customer.Authentication.Desktop
{
    /// <summary>Public-client authorization code/PKCE authentication. Tokens remain in memory.</summary>
    public sealed class DesktopAuthenticationClient : ICustomerResourceTokenProvider, IDisposable
    {
        private readonly CustomerAuthenticationOptions Options;
        private readonly HttpClient Http;
        private readonly SemaphoreSlim SessionLock = new SemaphoreSlim(1, 1);
        private readonly Action<Uri> OpenBrowser;
        private OpenIdConnectConfiguration? Configuration;
        private DateTimeOffset MetadataExpiresAt;
        private DesktopSession? CurrentSession;
        private readonly Dictionary<string, string[]> GrantedResourceScopes = new Dictionary<string, string[]>(StringComparer.Ordinal);
        private readonly Dictionary<string, AccessCredential> ResourceTokens = new Dictionary<string, AccessCredential>(StringComparer.Ordinal);

        public DesktopSession? Session => CurrentSession;
        public TimeSpan LoginTimeout { get; set; } = TimeSpan.FromMinutes(5);

        public DesktopAuthenticationClient(CustomerAuthenticationOptions options)
            : this(options, new HttpClientHandler { AllowAutoRedirect = false }, LaunchBrowser)
        {
        }

        internal DesktopAuthenticationClient(CustomerAuthenticationOptions options, HttpMessageHandler handler, Action<Uri> openBrowser)
        {
            options.Validate();
            Options = new CustomerAuthenticationOptions
            {
                Provider = options.Provider,
                ClientId = options.ClientId,
                Authority = options.Authority,
                ApiBaseAddress = options.ApiBaseAddress,
                Resource = options.Resource,
                Scopes = options.Scopes.ToArray(),
                AdditionalResources = options.AdditionalResources.Select(Item => new CustomerResourceOptions
                {
                    Resource = Item.Resource,
                    ApiBaseAddress = Item.ApiBaseAddress,
                    Scopes = Item.Scopes.ToArray()
                }).ToList()
            };
            if (!Options.Scopes.Contains("openid", StringComparer.Ordinal))
            {
                throw new ArgumentException("The desktop OIDC client requires the openid scope.", nameof(options));
            }
            Http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
            OpenBrowser = openBrowser;
        }

        public async Task<DesktopSession> LoginAsync(CancellationToken cancellationToken = default)
        {
            await SessionLock.WaitAsync(cancellationToken);
            try
            {
                CurrentSession = null;
                ResourceTokens.Clear();
                GrantedResourceScopes.Clear();
                OpenIdConnectConfiguration Metadata = await GetConfigurationAsync(false, cancellationToken);
                using CancellationTokenSource Timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                Timeout.CancelAfter(LoginTimeout);
                using TcpListener Listener = new TcpListener(IPAddress.Loopback, 0);
                Listener.Start();
                int Port = ((IPEndPoint)Listener.LocalEndpoint).Port;
                string RedirectUri = $"http://127.0.0.1:{Port}/callback";
                string State = RandomValue();
                string Nonce = RandomValue();
                string Verifier = RandomValue();
                Dictionary<string, string> Parameters = new Dictionary<string, string>
                {
                    ["client_id"] = Options.ClientId,
                    ["response_type"] = "code",
                    ["redirect_uri"] = RedirectUri,
                    ["scope"] = string.Join(" ", Options.GetScopes()),
                    ["resource"] = Options.Resource,
                    ["state"] = State,
                    ["nonce"] = Nonce,
                    ["code_challenge"] = Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier))),
                    ["code_challenge_method"] = "S256"
                };
                Task<string> Callback = ReceiveCallbackAsync(Listener, new Uri(RedirectUri), State, Timeout.Token);
                try
                {
                    string Additional = string.Concat(Options.AdditionalResources.Select(Item => "&resource=" + Uri.EscapeDataString(Item.Resource)));
                    OpenBrowser(new Uri(Metadata.AuthorizationEndpoint + "?" + EncodeForm(Parameters) + Additional));
                    string Code = await Callback;
                    using JsonDocument Tokens = await PostFormAsync(Metadata.TokenEndpoint, new Dictionary<string, string>
                    {
                        ["grant_type"] = "authorization_code",
                        ["client_id"] = Options.ClientId,
                        ["redirect_uri"] = RedirectUri,
                        ["code"] = Code,
                        ["code_verifier"] = Verifier,
                        ["resource"] = Options.Resource
                    }, Timeout.Token);
                    CurrentSession = await ValidateTokensAsync(Tokens.RootElement, Nonce, null, Options.Resource, Timeout.Token);
                    ResourceTokens[Options.Resource] = new AccessCredential(CurrentSession.AccessToken, CurrentSession.AccessTokenExpiresAt);
                    GrantedResourceScopes[Options.Resource] = CurrentSession.Scopes;
                    return CurrentSession;
                }
                finally
                {
                    await Timeout.CancelAsync();
                    Listener.Stop();
                    try
                    {
                        await Callback;
                    }
                    catch (Exception) when (Callback.IsCompleted)
                    {
                        // Observe the abandoned callback when browser launch or cancellation failed.
                    }
                }
            }
            finally
            {
                SessionLock.Release();
            }
        }

        public Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default)
        {
            return GetAccessTokenAsync(Options.Resource, cancellationToken);
        }

        public async Task<string> GetAccessTokenAsync(string resource, CancellationToken cancellationToken = default)
        {
            Options.GetApiBaseAddress(resource);
            await SessionLock.WaitAsync(cancellationToken);
            try
            {
                DesktopSession Existing = RequireSession();
                if (ResourceTokens.TryGetValue(resource, out AccessCredential? Cached)
                    && Cached.AccessTokenExpiresAt > DateTimeOffset.UtcNow.AddSeconds(30))
                {
                    return Cached.AccessToken;
                }
                return (await RefreshCoreAsync(Existing, resource, cancellationToken)).AccessToken;
            }
            finally
            {
                SessionLock.Release();
            }
        }

        public async Task<DesktopSession> RefreshAsync(CancellationToken cancellationToken = default)
        {
            await SessionLock.WaitAsync(cancellationToken);
            try
            {
                return await RefreshCoreAsync(RequireSession(), Options.Resource, cancellationToken);
            }
            finally
            {
                SessionLock.Release();
            }
        }

        private async Task<DesktopSession> RefreshCoreAsync(DesktopSession existing, string resource, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(existing.RefreshToken))
            {
                CurrentSession = null;
                ResourceTokens.Clear();
                GrantedResourceScopes.Clear();
                throw new CustomerAuthenticationException("login_required", "Interactive sign-in is required.");
            }
            OpenIdConnectConfiguration Metadata = await GetConfigurationAsync(false, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using JsonDocument Tokens = await PostFormAsync(Metadata.TokenEndpoint, new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["client_id"] = Options.ClientId,
                    ["refresh_token"] = existing.RefreshToken,
                    ["resource"] = resource,
                    ["scope"] = string.Join(" ", GetGrantedResourceScopes(resource))
                }, cancellationToken);
                DesktopSession Replacement = await ValidateTokensAsync(Tokens.RootElement, existing.Nonce, existing, resource, cancellationToken);
                if (string.IsNullOrEmpty(Replacement.RefreshToken) || Replacement.RefreshToken == existing.RefreshToken)
                {
                    throw new CustomerAuthenticationException("invalid_response", "The server did not rotate the refresh token.");
                }
                CurrentSession = resource == Options.Resource ? Replacement : new DesktopSession(
                    Replacement.User, existing.AccessToken, Replacement.RefreshToken, existing.AccessTokenExpiresAt,
                    Replacement.SessionExpiresAt, Replacement.Nonce, existing.Scopes);
                ResourceTokens[resource] = new AccessCredential(Replacement.AccessToken, Replacement.AccessTokenExpiresAt);
                GrantedResourceScopes[resource] = Replacement.Scopes;
                return Replacement;
            }
            catch (CustomerAuthenticationException Failure) when (Failure.Code == "resource_denied")
            {
                // The issuer rejects invalid_target before redeeming the shared refresh credential.
                ResourceTokens.Remove(resource);
                throw;
            }
            catch
            {
                // A request may have rotated the token even when its response was lost. Never retry that token.
                CurrentSession = null;
                ResourceTokens.Clear();
                GrantedResourceScopes.Clear();
                throw;
            }
        }

        public async Task SignOutAsync(CancellationToken cancellationToken = default)
        {
            await SessionLock.WaitAsync(cancellationToken);
            try
            {
                CurrentSession = null;
                ResourceTokens.Clear();
                GrantedResourceScopes.Clear();
            }
            finally
            {
                SessionLock.Release();
            }
        }

        /// <summary>Revoke the connection, then clear local tokens even if remote revocation fails.</summary>
        public async Task DisconnectAsync(CancellationToken cancellationToken = default)
        {
            await SessionLock.WaitAsync(cancellationToken);
            try
            {
                DesktopSession? Existing = CurrentSession;
                if (Existing is null)
                {
                    return;
                }
                OpenIdConnectConfiguration Metadata = await GetConfigurationAsync(false, cancellationToken);
                string Endpoint = Metadata.RevocationEndpoint;
                ValidateEndpoint(Endpoint);
                using HttpResponseMessage Response = await Http.PostAsync(Endpoint, new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["client_id"] = Options.ClientId,
                    ["token"] = Existing.RefreshToken ?? Existing.AccessToken,
                    ["token_type_hint"] = Existing.RefreshToken is null ? "access_token" : "refresh_token"
                }), cancellationToken);
                if (!Response.IsSuccessStatusCode)
                {
                    throw new CustomerAuthenticationException("revocation_failed", "The server did not confirm disconnection.");
                }
            }
            finally
            {
                CurrentSession = null;
                ResourceTokens.Clear();
                GrantedResourceScopes.Clear();
                SessionLock.Release();
            }
        }

        private DesktopSession RequireSession()
        {
            DesktopSession? Existing = CurrentSession;
            if (Existing is null || Existing.SessionExpiresAt <= DateTimeOffset.UtcNow)
            {
                CurrentSession = null;
                ResourceTokens.Clear();
                GrantedResourceScopes.Clear();
                throw new CustomerAuthenticationException("login_required", "Interactive sign-in is required.");
            }
            return Existing;
        }

        private async Task<DesktopSession> ValidateTokensAsync(
            JsonElement tokens,
            string nonce,
            DesktopSession? previous,
            string resource,
            CancellationToken cancellationToken)
        {
            string AccessToken = RequiredString(tokens, "access_token");
            if (!string.Equals(RequiredString(tokens, "token_type"), "Bearer", StringComparison.OrdinalIgnoreCase)
                || !tokens.TryGetProperty("expires_in", out JsonElement Lifetime) || Lifetime.ValueKind != JsonValueKind.Number
                || !Lifetime.TryGetInt32(out int Seconds)
                || Seconds <= 0 || Seconds > 86400)
            {
                throw new CustomerAuthenticationException("invalid_response", "The token lifetime or type is invalid.");
            }
            if (tokens.TryGetProperty("scope", out JsonElement ScopeValue) && ScopeValue.ValueKind != JsonValueKind.String)
            {
                throw new CustomerAuthenticationException("invalid_response", "The granted scopes are invalid.");
            }
            string[] GrantedScopes = tokens.TryGetProperty("scope", out JsonElement Scope)
                ? (Scope.GetString() ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries)
                : GetGrantedResourceScopes(resource);
            if (!GrantedScopes.Contains("openid", StringComparer.Ordinal)
                || GrantedScopes.Except(Options.GetResourceScopes(resource), StringComparer.Ordinal).Any()
                || GrantedScopes.Except(GetGrantedResourceScopes(resource), StringComparer.Ordinal).Any())
            {
                throw new CustomerAuthenticationException("invalid_response", "The token response changed the authorized scopes.");
            }
            string? RefreshToken = tokens.TryGetProperty("refresh_token", out _) ? RequiredString(tokens, "refresh_token") : null;
            if (previous is null && GrantedScopes.Contains("offline_access", StringComparer.Ordinal) && string.IsNullOrEmpty(RefreshToken))
            {
                throw new CustomerAuthenticationException("invalid_response", "The server did not return the requested refresh token.");
            }
            ClaimsPrincipal Principal;
            if (tokens.TryGetProperty("id_token", out JsonElement IdentityToken))
            {
                try
                {
                    Principal = await ValidateIdentityAsync(IdentityToken.GetString()!, AccessToken, nonce, previous, cancellationToken);
                }
                catch (Exception Failure) when (Failure is SecurityTokenException or OpenIdConnectProtocolException or ArgumentException)
                {
                    throw new CustomerAuthenticationException("invalid_identity", "The ID token could not be validated.");
                }
            }
            else if (previous is not null)
            {
                Principal = previous.User;
            }
            else
            {
                throw new CustomerAuthenticationException("invalid_response", "The server did not return an ID token.");
            }
            DateTimeOffset SessionExpiry = previous?.SessionExpiresAt ?? DateTimeOffset.UtcNow.AddHours(24);
            if (tokens.TryGetProperty("connection_expires_at", out JsonElement ConnectionExpiry))
            {
                if (ConnectionExpiry.ValueKind != JsonValueKind.Number || !ConnectionExpiry.TryGetInt64(out long UnixExpiry)
                    || UnixExpiry < 0 || UnixExpiry > 253402300799)
                {
                    throw new CustomerAuthenticationException("invalid_response", "The connection expiry is invalid.");
                }
                DateTimeOffset ProviderExpiry = DateTimeOffset.FromUnixTimeSeconds(UnixExpiry);
                if (ProviderExpiry < SessionExpiry)
                {
                    SessionExpiry = ProviderExpiry;
                }
            }
            if (SessionExpiry <= DateTimeOffset.UtcNow)
            {
                throw new CustomerAuthenticationException("login_required", "The connection has expired.");
            }
            DateTimeOffset AccessExpiry = DateTimeOffset.UtcNow.AddSeconds(Seconds);
            if (string.IsNullOrEmpty(RefreshToken) && AccessExpiry < SessionExpiry)
            {
                SessionExpiry = AccessExpiry;
            }
            if (AccessExpiry > SessionExpiry)
            {
                AccessExpiry = SessionExpiry;
            }
            return new DesktopSession(Principal, AccessToken, RefreshToken, AccessExpiry,
                SessionExpiry, nonce, GrantedScopes);
        }

        private async Task<ClaimsPrincipal> ValidateIdentityAsync(
            string token,
            string accessToken,
            string nonce,
            DesktopSession? previous,
            CancellationToken cancellationToken)
        {
            OpenIdConnectConfiguration Metadata = await GetConfigurationAsync(false, cancellationToken);
            JwtSecurityTokenHandler Handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
            ClaimsPrincipal Principal;
            SecurityToken Validated;
            try
            {
                Principal = Handler.ValidateToken(token, ValidationParameters(Metadata), out Validated);
            }
            catch (SecurityTokenSignatureKeyNotFoundException)
            {
                Metadata = await GetConfigurationAsync(true, cancellationToken);
                Principal = Handler.ValidateToken(token, ValidationParameters(Metadata), out Validated);
            }
            JwtSecurityToken Identity = (JwtSecurityToken)Validated;
            string? TokenNonce = Principal.FindFirst("nonce")?.Value;
            OpenIdConnectProtocolValidator Validator = new OpenIdConnectProtocolValidator
            {
                RequireNonce = previous is null,
                RequireTimeStampInNonce = false,
                RequireStateValidation = false
            };
            Validator.ValidateTokenResponse(new OpenIdConnectProtocolValidationContext
            {
                ClientId = Options.ClientId,
                Nonce = previous is null || TokenNonce is not null ? nonce : null,
                ValidatedIdToken = Identity,
                ProtocolMessage = new OpenIdConnectMessage { IdToken = token, AccessToken = accessToken }
            });
            string? Subject = Principal.FindFirst("sub")?.Value;
            if (string.IsNullOrEmpty(Subject)
                || (Identity.Audiences.Count() > 1 && Principal.FindFirst("azp")?.Value != Options.ClientId)
                || (Principal.HasClaim(Claim => Claim.Type == "azp") && Principal.FindFirst("azp")?.Value != Options.ClientId))
            {
                throw new CustomerAuthenticationException("invalid_identity", "The ID token identity is invalid.");
            }
            if (previous is not null && (Subject != previous.User.FindFirst("sub")?.Value
                || (Principal.HasClaim(Claim => Claim.Type == "auth_time") && Principal.FindFirst("auth_time")?.Value != previous.AuthenticationTime)
                || (Principal.HasClaim(Claim => Claim.Type == "azp") && Principal.FindFirst("azp")?.Value != previous.AuthorizedParty)))
            {
                throw new CustomerAuthenticationException("invalid_identity", "Refresh changed the authenticated identity.");
            }
            if (previous is not null)
            {
                foreach (string ClaimName in new[] { "auth_time", "azp" })
                {
                    Claim? Original = previous.User.FindFirst(ClaimName);
                    if (Original is not null && !Principal.HasClaim(Claim => Claim.Type == ClaimName))
                    {
                        ((ClaimsIdentity)Principal.Identity!).AddClaim(Original);
                    }
                }
            }
            return Principal;
        }

        private TokenValidationParameters ValidationParameters(OpenIdConnectConfiguration metadata)
        {
            return new TokenValidationParameters
            {
                ValidIssuer = Options.GetAuthority().AbsoluteUri,
                ValidAudience = Options.ClientId,
                IssuerSigningKeys = metadata.SigningKeys,
                ValidAlgorithms = metadata.IdTokenSigningAlgValuesSupported.Intersect(new[] { "RS256", "ES256" }),
                RequireSignedTokens = true,
                RequireExpirationTime = true,
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true,
                ClockSkew = TimeSpan.FromSeconds(30),
                NameClaimType = "name"
            };
        }

        private async Task<OpenIdConnectConfiguration> GetConfigurationAsync(bool force, CancellationToken cancellationToken)
        {
            if (!force && Configuration is not null && MetadataExpiresAt > DateTimeOffset.UtcNow)
            {
                return Configuration;
            }
            Uri Discovery = new Uri(Options.GetAuthority(), ".well-known/openid-configuration");
            string Document = await GetDocumentAsync(Discovery.AbsoluteUri, cancellationToken);
            OpenIdConnectConfiguration Metadata = new OpenIdConnectConfiguration(Document);
            if (Metadata.Issuer != Options.GetAuthority().AbsoluteUri)
            {
                throw new CustomerAuthenticationException("invalid_metadata", "Discovery returned a different issuer.");
            }
            ValidateEndpoint(Metadata.AuthorizationEndpoint);
            ValidateEndpoint(Metadata.TokenEndpoint);
            ValidateEndpoint(Metadata.JwksUri);
            if (!Metadata.IdTokenSigningAlgValuesSupported.Intersect(new[] { "RS256", "ES256" }).Any())
            {
                throw new CustomerAuthenticationException("invalid_metadata", "No supported ID-token signature algorithm was advertised.");
            }
            JsonWebKeySet Keys = new JsonWebKeySet(await GetDocumentAsync(Metadata.JwksUri, cancellationToken));
            foreach (SecurityKey Key in Keys.GetSigningKeys())
            {
                Metadata.SigningKeys.Add(Key);
            }
            Configuration = Metadata;
            MetadataExpiresAt = DateTimeOffset.UtcNow.AddHours(1);
            return Metadata;
        }

        private void ValidateEndpoint(string endpoint)
        {
            Uri Authority = Options.GetAuthority();
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out Uri? Address) || Address.Scheme != "https"
                || Address.GetLeftPart(UriPartial.Authority) != Authority.GetLeftPart(UriPartial.Authority)
                || !string.IsNullOrEmpty(Address.UserInfo) || !string.IsNullOrEmpty(Address.Fragment)
                || !string.IsNullOrEmpty(Address.Query))
            {
                throw new CustomerAuthenticationException("invalid_metadata", "Provider endpoints must use the configured HTTPS origin.");
            }
        }

        private async Task<string> GetDocumentAsync(string endpoint, CancellationToken cancellationToken)
        {
            ValidateEndpoint(endpoint);
            using HttpResponseMessage Response = await Http.GetAsync(endpoint, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!Response.IsSuccessStatusCode)
            {
                throw new CustomerAuthenticationException("discovery_failed", "Provider discovery is unavailable.");
            }
            return await ReadBoundedAsync(Response.Content, cancellationToken);
        }

        private async Task<JsonDocument> PostFormAsync(string endpoint, Dictionary<string, string> form, CancellationToken cancellationToken)
        {
            ValidateEndpoint(endpoint);
            using HttpRequestMessage Request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new FormUrlEncodedContent(form)
            };
            using HttpResponseMessage Response = await Http.SendAsync(Request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            string Body = await ReadBoundedAsync(Response.Content, cancellationToken);
            JsonDocument Document;
            try
            {
                Document = JsonDocument.Parse(Body);
            }
            catch (JsonException)
            {
                throw new CustomerAuthenticationException("invalid_response", "The provider returned an invalid token response.");
            }
            if (Document.RootElement.ValueKind != JsonValueKind.Object
                || Document.RootElement.EnumerateObject().GroupBy(Property => Property.Name).Any(Group => Group.Count() > 1))
            {
                Document.Dispose();
                throw new CustomerAuthenticationException("invalid_response", "The provider returned an ambiguous token response.");
            }
            if (!Response.IsSuccessStatusCode || Document.RootElement.TryGetProperty("error", out _))
            {
                string? ProtocolError = Document.RootElement.TryGetProperty("error", out JsonElement ErrorValue)
                    && ErrorValue.ValueKind == JsonValueKind.String ? ErrorValue.GetString() : null;
                string Error = ProtocolError switch
                {
                    "invalid_target" => "resource_denied",
                    "invalid_grant" => "login_required",
                    _ => "token_request_failed"
                };
                Document.Dispose();
                throw new CustomerAuthenticationException(Error, "The token request failed. Sign in again if the connection expired.");
            }
            return Document;
        }

        private static async Task<string> ReadBoundedAsync(HttpContent content, CancellationToken cancellationToken)
        {
            const int MaximumBytes = 1024 * 1024;
            await using Stream Input = await content.ReadAsStreamAsync(cancellationToken);
            using MemoryStream Output = new MemoryStream();
            byte[] Buffer = new byte[8192];
            int Count;
            while ((Count = await Input.ReadAsync(Buffer, cancellationToken)) > 0)
            {
                if (Output.Length + Count > MaximumBytes)
                {
                    throw new CustomerAuthenticationException("invalid_response", "The provider response exceeded the size limit.");
                }
                Output.Write(Buffer, 0, Count);
            }
            return Encoding.UTF8.GetString(Output.ToArray());
        }

        private static async Task<string> ReceiveCallbackAsync(TcpListener listener, Uri redirectUri, string state, CancellationToken cancellationToken)
        {
            while (true)
            {
                using TcpClient Connection = await listener.AcceptTcpClientAsync(cancellationToken);
                using NetworkStream Stream = Connection.GetStream();
                using CancellationTokenSource RequestTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                RequestTimeout.CancelAfter(TimeSpan.FromSeconds(2));
                string? Request;
                try
                {
                    Request = await ReadCallbackHeadersAsync(Stream, RequestTimeout.Token);
                }
                catch (Exception Failure) when (Failure is IOException or OperationCanceledException)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    continue;
                }
                string[] Lines = Request?.Split("\r\n") ?? Array.Empty<string>();
                string[] RequestLine = Lines.FirstOrDefault()?.Split(' ') ?? Array.Empty<string>();
                string[] Hosts = Lines.Skip(1).Where(Line => Line.StartsWith("Host:", StringComparison.OrdinalIgnoreCase)).ToArray();
                Uri? Address = null;
                bool ValidPath = RequestLine.Length == 3 && RequestLine[0] == "GET"
                    && RequestLine[2] == "HTTP/1.1" && RequestLine[1].StartsWith("/callback?", StringComparison.Ordinal)
                    && Uri.TryCreate(redirectUri, RequestLine[1], out Address)
                    && Address.AbsolutePath == redirectUri.AbsolutePath && Address.Authority == redirectUri.Authority
                    && Hosts.Length == 1 && Hosts[0][5..].Trim() == redirectUri.Authority
                    && !Lines.Skip(1).Any(Line => Line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)
                        || Line.StartsWith("Transfer-Encoding:", StringComparison.OrdinalIgnoreCase));
                Dictionary<string, string[]> Query = ValidPath ? ParseCallbackQuery(Address!.Query) : new Dictionary<string, string[]>();
                Query.TryGetValue("state", out string[]? States);
                Query.TryGetValue("code", out string[]? Codes);
                Query.TryGetValue("error", out string[]? Errors);
                bool ValidState = States?.Length == 1 && CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(States[0]), Encoding.UTF8.GetBytes(state));
                bool ValidResponse = (Codes?.Length == 1 && !string.IsNullOrEmpty(Codes[0]) && Errors is null)
                    || (Errors?.Length == 1 && Codes is null);
                bool Accepted = ValidPath && ValidState && ValidResponse;
                byte[] Body = Encoding.UTF8.GetBytes(Accepted ? "You may close this window and return to the application." : "Invalid callback.");
                string Status = Accepted ? "200 OK" : "400 Bad Request";
                byte[] Headers = Encoding.ASCII.GetBytes($"HTTP/1.1 {Status}\r\nContent-Type: text/plain; charset=utf-8\r\n"
                    + $"Content-Length: {Body.Length}\r\nConnection: close\r\nCache-Control: no-store\r\n"
                    + "Content-Security-Policy: default-src 'none'; frame-ancestors 'none'\r\n\r\n");
                try
                {
                    await Stream.WriteAsync(Headers, RequestTimeout.Token);
                    await Stream.WriteAsync(Body, RequestTimeout.Token);
                }
                catch (Exception Failure) when (Failure is IOException or OperationCanceledException)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }
                if (!Accepted)
                {
                    continue;
                }
                if (Errors is not null)
                {
                    throw new CustomerAuthenticationException("access_denied", "The connection was not approved.");
                }
                return Codes![0];
            }
        }

        private static async Task<string?> ReadCallbackHeadersAsync(NetworkStream stream, CancellationToken cancellationToken)
        {
            byte[] Buffer = new byte[8192];
            int Length = 0;
            while (Length < Buffer.Length)
            {
                int Count = await stream.ReadAsync(Buffer.AsMemory(Length), cancellationToken);
                if (Count == 0)
                {
                    return null;
                }
                Length += Count;
                string Headers = Encoding.ASCII.GetString(Buffer, 0, Length);
                int End = Headers.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                if (End >= 0)
                {
                    return End + 4 == Length ? Headers[..End] : null;
                }
            }
            return null;
        }

        private static Dictionary<string, string[]> ParseCallbackQuery(string query)
        {
            return query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(Item => Item.Split('=', 2))
                .GroupBy(Pair => Uri.UnescapeDataString(Pair[0].Replace('+', ' ')), StringComparer.Ordinal)
                .ToDictionary(Group => Group.Key,
                    Group => Group.Select(Pair => Pair.Length == 2 ? Uri.UnescapeDataString(Pair[1].Replace('+', ' ')) : string.Empty).ToArray(),
                    StringComparer.Ordinal);
        }

        private static string RequiredString(JsonElement document, string name)
        {
            if (!document.TryGetProperty(name, out JsonElement Value) || Value.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(Value.GetString()))
            {
                throw new CustomerAuthenticationException("invalid_response", "The token response is missing a required field.");
            }
            return Value.GetString()!;
        }

        private static string RandomValue()
        {
            return Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        }

        private static string EncodeForm(Dictionary<string, string> values)
        {
            return string.Join("&", values.Select(Pair => Uri.EscapeDataString(Pair.Key) + "=" + Uri.EscapeDataString(Pair.Value)));
        }

        private static void LaunchBrowser(Uri address)
        {
            Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true });
        }

        private string[] GetGrantedResourceScopes(string resource)
        {
            return GrantedResourceScopes.TryGetValue(resource, out string[]? Granted) ? Granted : Options.GetResourceScopes(resource);
        }

        private sealed record AccessCredential(string AccessToken, DateTimeOffset AccessTokenExpiresAt);

        public void Dispose()
        {
            CurrentSession = null;
            ResourceTokens.Clear();
            GrantedResourceScopes.Clear();
            Http.Dispose();
            SessionLock.Dispose();
        }
    }
}
