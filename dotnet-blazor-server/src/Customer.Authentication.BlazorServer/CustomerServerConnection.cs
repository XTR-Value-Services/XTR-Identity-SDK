using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Customer.Authentication.BlazorServer
{
    public sealed class CustomerServerConnection : ICustomerResourceTokenProvider
    {
        private readonly ICustomerSessionStore Store;
        private readonly AuthenticationStateProvider State;
        private readonly IHttpContextAccessor Context;
        private readonly IHttpClientFactory Clients;
        private readonly IOptionsMonitor<OpenIdConnectOptions> Oidc;
        private readonly CustomerAuthenticationOptions Options;

        public CustomerServerConnection(
            ICustomerSessionStore store,
            AuthenticationStateProvider state,
            IHttpContextAccessor context,
            IHttpClientFactory clients,
            IOptionsMonitor<OpenIdConnectOptions> oidc,
            CustomerAuthenticationOptions options)
        {
            Store = store;
            State = state;
            Context = context;
            Clients = clients;
            Oidc = oidc;
            Options = options;
        }

        public Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default)
        {
            return GetAccessTokenAsync(Options.Resource, cancellationToken);
        }

        public async Task<string> GetAccessTokenAsync(string resource, CancellationToken cancellationToken = default)
        {
            Options.GetApiBaseAddress(resource);
            string Suffix = resource == Options.Resource ? string.Empty : ":" + resource;
            string Key = await GetSessionIdAsync();
            await using IAsyncDisposable Lease = await Store.AcquireAsync(Key, cancellationToken);
            AuthenticationTicket Ticket = await RequireTicketAsync(Key);
            string? AccessToken = Ticket.Properties.GetTokenValue("access_token" + Suffix);
            if (DateTimeOffset.TryParse(Ticket.Properties.GetTokenValue("expires_at" + Suffix), CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out DateTimeOffset Expires) && Expires > DateTimeOffset.UtcNow.AddSeconds(30)
                && !string.IsNullOrEmpty(AccessToken))
            {
                return AccessToken;
            }
            string[] GrantedScopes = Ticket.Properties.GetTokenValue("scope" + Suffix)?.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                ?? Options.GetResourceScopes(resource);
            string? RefreshToken = Ticket.Properties.GetTokenValue("refresh_token");
            if (string.IsNullOrEmpty(RefreshToken))
            {
                await Store.RemoveConnectionAsync(Key);
                throw Reconnect();
            }
            OpenIdConnectConfiguration Configuration = await GetConfigurationAsync(cancellationToken);
            using HttpClient Client = Clients.CreateClient(CustomerAuthenticationDefaults.OidcBackchannel);
            try
            {
                using HttpResponseMessage Response = await Client.PostAsync(Configuration.TokenEndpoint, new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["client_id"] = Options.ClientId,
                    ["refresh_token"] = RefreshToken,
                    ["resource"] = resource,
                    ["scope"] = string.Join(" ", GrantedScopes)
                }), cancellationToken);
                if (!Response.IsSuccessStatusCode)
                {
                    using JsonDocument? Error = await Response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken);
                    if (Error?.RootElement.TryGetProperty("error", out JsonElement Code) == true
                        && Code.ValueKind == JsonValueKind.String && Code.GetString() == "invalid_target")
                    {
                        throw new CustomerAuthenticationException("resource_denied", "Access to the requested API is unavailable.");
                    }
                    throw Reconnect();
                }
                using JsonDocument Body = await Response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken)
                    ?? throw Reconnect();
                JsonElement Root = Body.RootElement;
                string NewAccess = Root.GetProperty("access_token").GetString() ?? throw Reconnect();
                string NewRefresh = Root.GetProperty("refresh_token").GetString() ?? throw Reconnect();
                int Seconds = Root.GetProperty("expires_in").GetInt32();
                if (string.IsNullOrWhiteSpace(NewAccess) || string.IsNullOrWhiteSpace(NewRefresh) || NewRefresh == RefreshToken
                    || Seconds <= 0 || !string.Equals(Root.GetProperty("token_type").GetString(), "Bearer", StringComparison.OrdinalIgnoreCase))
                {
                    throw Reconnect();
                }
                if (Root.TryGetProperty("id_token", out JsonElement IdentityToken))
                {
                    await ValidateRefreshedIdentityAsync(IdentityToken.GetString()!, NewAccess, Ticket, Configuration, cancellationToken);
                    SetToken(Ticket.Properties, "id_token", IdentityToken.GetString()!);
                }
                if (Root.TryGetProperty("scope", out JsonElement Scope))
                {
                    string[] Granted = (Scope.GetString() ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    string[] Original = Options.GetResourceScopes(resource);
                    if (Granted.Except(Original, StringComparer.Ordinal).Any()
                        || Granted.Except(GrantedScopes, StringComparer.Ordinal).Any())
                    {
                        throw Reconnect();
                    }
                    GrantedScopes = Granted;
                }
                SetToken(Ticket.Properties, "scope" + Suffix, string.Join(' ', GrantedScopes));
                DateTimeOffset NewExpiry = DateTimeOffset.UtcNow.AddSeconds(Seconds);
                if (Root.TryGetProperty("connection_expires_at", out JsonElement ConnectionExpiry))
                {
                    DateTimeOffset AbsoluteExpiry = DateTimeOffset.FromUnixTimeSeconds(ConnectionExpiry.GetInt64());
                    if (AbsoluteExpiry < Ticket.Properties.ExpiresUtc)
                    {
                        Ticket.Properties.ExpiresUtc = AbsoluteExpiry;
                    }
                    if (AbsoluteExpiry <= DateTimeOffset.UtcNow)
                    {
                        throw Reconnect();
                    }
                }
                if (NewExpiry > Ticket.Properties.ExpiresUtc)
                {
                    NewExpiry = Ticket.Properties.ExpiresUtc.Value;
                }
                SetToken(Ticket.Properties, "access_token" + Suffix, NewAccess);
                SetToken(Ticket.Properties, "refresh_token", NewRefresh);
                SetToken(Ticket.Properties, "expires_at" + Suffix, NewExpiry.ToString("O", CultureInfo.InvariantCulture));
                if (!await Store.RenewConnectionAsync(Key, Ticket))
                {
                    throw Reconnect();
                }
                return NewAccess;
            }
            catch (CustomerAuthenticationException Failure) when (Failure.Code == "resource_denied")
            {
                // This explicit rejection happens before refresh redemption; other resources remain connected.
                throw;
            }
            catch (Exception Failure) when (Failure is HttpRequestException or OperationCanceledException or JsonException
                or KeyNotFoundException or InvalidOperationException or CustomerAuthenticationException or SecurityTokenException
                or OpenIdConnectProtocolException or ArgumentException or FormatException)
            {
                // A transport failure may occur after rotation commits. Never resend the previous refresh token.
                await Store.RemoveConnectionAsync(Key);
                throw new CustomerAuthenticationException("reconnect_required", "The connection must be established again.", Failure);
            }
        }

        public async Task<Guid?> GetSelectedOrganizationAsync()
        {
            AuthenticationTicket Ticket = await RequireTicketAsync(await GetSessionIdAsync());
            return Ticket.Properties.Items.TryGetValue("customer.organization", out string? Value) && Guid.TryParse(Value, out Guid Id) ? Id : null;
        }

        public async Task SelectOrganizationAsync(Guid organizationId, CustomerApiClient api, CancellationToken cancellationToken = default)
        {
            CustomerPage<CustomerOrganization> Organizations = await api.GetOrganizationsAsync(cancellationToken: cancellationToken);
            if (!Organizations.Items.Any(Item => Item.OrganizationId == organizationId))
            {
                throw new CustomerAuthenticationException("organization_denied", "Select an organization returned by this connection.");
            }
            string Key = await GetSessionIdAsync();
            await using IAsyncDisposable Lease = await Store.AcquireAsync(Key, cancellationToken);
            AuthenticationTicket Ticket = await RequireTicketAsync(Key);
            Ticket.Properties.Items["customer.organization"] = organizationId.ToString("D");
            if (!await Store.RenewConnectionAsync(Key, Ticket))
            {
                throw Reconnect();
            }
        }

        public async Task DisconnectAsync(CancellationToken cancellationToken = default)
        {
            string Key = await GetSessionIdAsync();
            await using IAsyncDisposable Lease = await Store.AcquireAsync(Key, cancellationToken);
            AuthenticationTicket Ticket = await RequireTicketAsync(Key);
            OpenIdConnectConfiguration Configuration = await GetConfigurationAsync(cancellationToken);
            string? Token = Ticket.Properties.GetTokenValue("refresh_token") ?? Ticket.Properties.GetTokenValue("access_token");
            if (string.IsNullOrEmpty(Token) || string.IsNullOrEmpty(Configuration.RevocationEndpoint))
            {
                throw new CustomerAuthenticationException("revocation_failed", "The provider did not expose a revocable connection.");
            }
            ValidateEndpoint(Configuration.RevocationEndpoint);
            using HttpClient Client = Clients.CreateClient(CustomerAuthenticationDefaults.OidcBackchannel);
            using HttpResponseMessage Response = await Client.PostAsync(Configuration.RevocationEndpoint, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = Options.ClientId,
                ["token"] = Token
            }), cancellationToken);
            if (!Response.IsSuccessStatusCode)
            {
                throw new CustomerAuthenticationException("revocation_failed", "Remote revocation failed; the local connection is retained for retry.");
            }
            await Store.RemoveConnectionAsync(Key);
        }

        public async Task SignOutAsync(CancellationToken cancellationToken = default)
        {
            string Key = await GetSessionIdAsync();
            await using IAsyncDisposable Lease = await Store.AcquireAsync(Key, cancellationToken);
            await Store.RemoveConnectionAsync(Key);
        }

        internal async Task<string> GetSessionIdAsync()
        {
            ClaimsPrincipal? Principal;
            if (Context.HttpContext?.GetEndpoint()?.Metadata.GetMetadata<CustomerAuthenticationEndpoint>() is not null)
            {
                AuthenticateResult Session = await Context.HttpContext.AuthenticateAsync(CustomerAuthenticationDefaults.CookieScheme);
                return Session.Principal?.FindFirst(CustomerAuthenticationDefaults.SessionClaim)?.Value ?? throw Reconnect();
            }
            try
            {
                Principal = (await State.GetAuthenticationStateAsync()).User;
            }
            catch (InvalidOperationException)
            {
                Principal = Context.HttpContext is null ? null
                    : (await Context.HttpContext.AuthenticateAsync(CustomerAuthenticationDefaults.CookieScheme)).Principal;
            }
            return Principal?.FindFirst(CustomerAuthenticationDefaults.SessionClaim)?.Value ?? throw Reconnect();
        }

        private async Task<AuthenticationTicket> RequireTicketAsync(string key)
        {
            return await Store.RetrieveConnectionAsync(key) ?? throw Reconnect();
        }

        private async Task<OpenIdConnectConfiguration> GetConfigurationAsync(CancellationToken cancellationToken)
        {
            OpenIdConnectConfiguration Configuration = await Oidc.Get(CustomerAuthenticationDefaults.OidcScheme)
                .ConfigurationManager!.GetConfigurationAsync(cancellationToken);
            if (Configuration.Issuer != Options.GetAuthority().AbsoluteUri)
            {
                throw new CustomerAuthenticationException("invalid_issuer", "Discovery returned an unexpected issuer.");
            }
            ValidateEndpoint(Configuration.TokenEndpoint);
            return Configuration;
        }

        private void ValidateEndpoint(string endpoint)
        {
            CustomerIssuerBackchannelHandler.ValidateEndpoint(endpoint, Options.GetAuthority());
        }

        private async Task ValidateRefreshedIdentityAsync(
            string token,
            string accessToken,
            AuthenticationTicket ticket,
            OpenIdConnectConfiguration configuration,
            CancellationToken cancellationToken)
        {
            TokenValidationParameters Parameters = new TokenValidationParameters
            {
                ValidIssuer = Options.GetAuthority().AbsoluteUri,
                ValidAudience = Options.ClientId,
                IssuerSigningKeys = configuration.SigningKeys,
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true,
                RequireSignedTokens = true,
                RequireExpirationTime = true,
                ClockSkew = TimeSpan.FromSeconds(30),
                ValidAlgorithms = new[] { SecurityAlgorithms.RsaSha256, SecurityAlgorithms.RsaSha384, SecurityAlgorithms.RsaSha512,
                    SecurityAlgorithms.EcdsaSha256, SecurityAlgorithms.EcdsaSha384, SecurityAlgorithms.EcdsaSha512 }
            };
            JsonWebTokenHandler Handler = new JsonWebTokenHandler { MapInboundClaims = false };
            TokenValidationResult Result = await Handler.ValidateTokenAsync(token, Parameters);
            if (!Result.IsValid && Result.Exception is SecurityTokenSignatureKeyNotFoundException)
            {
                Oidc.Get(CustomerAuthenticationDefaults.OidcScheme).ConfigurationManager!.RequestRefresh();
                OpenIdConnectConfiguration Updated = await GetConfigurationAsync(cancellationToken);
                Parameters.IssuerSigningKeys = Updated.SigningKeys;
                Result = await Handler.ValidateTokenAsync(token, Parameters);
            }
            if (!Result.IsValid || Result.ClaimsIdentity.FindFirst("sub")?.Value != ticket.Principal.FindFirst("sub")?.Value)
            {
                throw Reconnect();
            }
            JsonWebToken Validated = (JsonWebToken)Result.SecurityToken;
            string? AuthorizedParty = Result.ClaimsIdentity.FindFirst("azp")?.Value;
            string? Nonce = Result.ClaimsIdentity.FindFirst("nonce")?.Value;
            ticket.Properties.Items.TryGetValue("customer.nonce", out string? OriginalNonce);
            if ((Validated.Audiences.Count() > 1 && AuthorizedParty != Options.ClientId)
                || (AuthorizedParty is not null && AuthorizedParty != Options.ClientId)
                || (Nonce is not null && Nonce != OriginalNonce))
            {
                throw Reconnect();
            }
            string? AuthenticationTime = Result.ClaimsIdentity.FindFirst("auth_time")?.Value;
            if (AuthenticationTime is not null && AuthenticationTime != ticket.Principal.FindFirst("auth_time")?.Value)
            {
                throw Reconnect();
            }
            OpenIdConnectProtocolValidator Protocol = new OpenIdConnectProtocolValidator
            {
                RequireNonce = false,
                RequireTimeStampInNonce = false
            };
            Protocol.ValidateTokenResponse(new OpenIdConnectProtocolValidationContext
            {
                ClientId = Options.ClientId,
                Nonce = Nonce is null ? null : OriginalNonce,
                ValidatedIdToken = new JwtSecurityToken(token),
                ProtocolMessage = new OpenIdConnectMessage { IdToken = token, AccessToken = accessToken }
            });
        }

        private static void SetToken(AuthenticationProperties properties, string name, string value)
        {
            List<AuthenticationToken> Tokens = properties.GetTokens().Where(Token => Token.Name != name).ToList();
            Tokens.Add(new AuthenticationToken { Name = name, Value = value });
            properties.StoreTokens(Tokens);
        }

        private static CustomerAuthenticationException Reconnect()
        {
            return new CustomerAuthenticationException("reconnect_required", "Sign in to establish a new connection.");
        }
    }
}
