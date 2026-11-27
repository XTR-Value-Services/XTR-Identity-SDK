using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Customer.Authentication;
using Customer.Authentication.Desktop;
using Microsoft.IdentityModel.Tokens;

namespace Customer.Authentication.Desktop.Checks
{
    internal static class Program
    {
        private static int Checks;

        private static async Task Main()
        {
            foreach (CustomerProvider Provider in new[] { CustomerProvider.MCS, CustomerProvider.XTR })
            {
                using FakeProvider Server = new FakeProvider();
                using DesktopAuthenticationClient Client = CreateClient(Server, Provider);
                DesktopSession Session = await Client.LoginAsync();
                Check(Session.User.FindFirst("sub")?.Value == FakeProvider.Subject, $"{Provider} signed identity");
                Check(Server.PkceVerified && Server.CallbackRejectedBadState, "PKCE and state-bound real loopback callback");
                Check(Session.SessionExpiresAt <= DateTimeOffset.UtcNow.AddHours(24), "absolute session lifetime");
                Check(Session.SessionExpiresAt.ToUnixTimeSeconds() == Server.ConnectionExpiry, "provider absolute expiry honored");
                Check(await Client.GetAccessTokenAsync() == "access-1", "access token retrieval");
                await Client.RefreshAsync();
                Check(Server.RefreshCount == 1 && await Client.GetAccessTokenAsync() == "access-2", "rotating refresh");
                Check(Client.Session!.SessionExpiresAt == Session.SessionExpiresAt, "refresh does not extend session deadline");
                await Client.DisconnectAsync();
                Check(Server.RevokedToken == "refresh-2" && Client.Session is null, "disconnect revokes current refresh token");
                await ExpectFailureAsync(() => Client.GetAccessTokenAsync(), "disconnected client requires login");
            }

            using (FakeProvider Server = new FakeProvider { AccessLifetime = 1 })
            using (DesktopAuthenticationClient Client = CreateClient(Server))
            {
                await Client.LoginAsync();
                Server.AccessLifetime = 300;
                string[] Tokens = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Client.GetAccessTokenAsync()));
                Check(Server.RefreshCount == 1 && Tokens.All(Token => Token == "access-2"), "concurrent requests share refresh");
                await Client.SignOutAsync();
                Check(Server.RevokedToken is null && Client.Session is null, "local logout does not revoke provider connection");
            }

            foreach (string Failure in new[] { "nonce", "audience", "issuer", "signature", "expired", "missing_id" })
            {
                using FakeProvider Server = new FakeProvider { IdentityFailure = Failure };
                using DesktopAuthenticationClient Client = CreateClient(Server);
                await ExpectFailureAsync(() => Client.LoginAsync(), "reject " + Failure);
                Check(Client.Session is null, "invalid login leaves no session");
            }

            foreach (string Failure in new[] { "same_refresh", "missing_refresh", "subject", "nonce", "transport", "duplicate", "invalid_grant" })
            {
                using FakeProvider Server = new FakeProvider();
                using DesktopAuthenticationClient Client = CreateClient(Server);
                await Client.LoginAsync();
                Server.RefreshFailure = Failure;
                await ExpectFailureAsync(() => Client.RefreshAsync(), "reject refresh " + Failure);
                Check(Client.Session is null && Server.RefreshCount == 1, "failed refresh is not replayed");
            }

            using (FakeProvider Server = new FakeProvider { ForeignMetadata = true })
            using (DesktopAuthenticationClient Client = CreateClient(Server))
            {
                await ExpectFailureAsync(() => Client.LoginAsync(), "foreign token endpoint rejected before browser");
                Check(Server.TokenCount == 0, "no code or token sent to foreign origin");
            }

            using (FakeProvider Server = new FakeProvider())
            using (DesktopAuthenticationClient Client = new DesktopAuthenticationClient(Options(), Server, _ => { }))
            {
                Client.LoginTimeout = TimeSpan.FromMilliseconds(100);
                await ExpectFailureAsync(() => Client.LoginAsync(), "callback timeout closes listener");
            }

            using (FakeProvider Server = new FakeProvider { DenyConsent = true })
            using (DesktopAuthenticationClient Client = CreateClient(Server))
            {
                await ExpectFailureAsync(() => Client.LoginAsync(), "consent denial");
                Check(Server.TokenCount == 0, "denial does not exchange a code");
            }

            using (FakeProvider Server = new FakeProvider { AccessLifetime = 1 })
            using (DesktopAuthenticationClient Client = CreateCombinedClient(Server))
            {
                DesktopSession Initial = await Client.LoginAsync();
                Check(Server.AuthorizationResources.Order().SequenceEqual(new[] { "urn:xtr:authentication-api", "urn:xtr:valuation-api" }),
                    "one browser request includes both resources");
                Check(Server.AuthorizationScopes.Contains("valuation.models.read") && Server.AuthorizationScopes.Contains("auth.profile.read"),
                    "combined consent includes both permission sets");
                Server.AccessLifetime = 300;
                string[] Results = await Task.WhenAll(Enumerable.Range(0, 30).Select(Index =>
                    Client.GetAccessTokenAsync(Index % 2 == 0 ? "urn:xtr:authentication-api" : "urn:xtr:valuation-api")));
                Check(Server.RefreshCount == 2 && Server.BrowserCount == 1 && Server.ValidRefreshSequence,
                    "concurrent resource requests serialize one rotating family without another browser");
                Check(Results.Where((_, Index) => Index % 2 == 0).Distinct().Count() == 1
                    && Results.Where((_, Index) => Index % 2 == 1).Distinct().Count() == 1 && Results[0] != Results[1],
                    "resource caches never return another API credential");
                Check(Client.Session!.SessionExpiresAt == Initial.SessionExpiresAt, "combined connection retains absolute expiry");
                await ExpectFailureAsync(() => Client.GetAccessTokenAsync("urn:unconfigured"), "unknown resource denied before token request");
                await Client.DisconnectAsync();
                Check(Server.RevokedToken == "refresh-3" && Client.Session is null, "disconnect revokes shared family credential");
            }
            using (FakeProvider Server = new FakeProvider { RejectedResource = "urn:xtr:valuation-api" })
            using (DesktopAuthenticationClient Client = CreateCombinedClient(Server))
            {
                await Client.LoginAsync();
                await ExpectFailureAsync(() => Client.GetAccessTokenAsync("urn:xtr:valuation-api"), "explicit resource denial");
                Check(Client.Session is not null && await Client.GetAccessTokenAsync() == "access-1", "resource denial preserves unaffected API");
                await Client.RefreshAsync();
                Check(Server.ValidRefreshSequence, "resource denial does not consume shared refresh credential");
            }
            foreach (bool Combined in new[] { false, true })
            {
                using FakeProvider Server = new FakeProvider { NarrowInitialScopes = true };
                using DesktopAuthenticationClient Client = Combined ? CreateCombinedClient(Server) : CreateClient(Server);
                await Client.LoginAsync();
                await ExpectFailureAsync(() => Client.RefreshAsync(), "reject restored scope after initial narrowing");
                Check(Client.Session is null, "scope expansion clears the whole connection");
            }
            using (FakeProvider Server = new FakeProvider { NarrowFirstValuationScopes = true, AccessLifetime = 1 })
            using (DesktopAuthenticationClient Client = CreateCombinedClient(Server))
            {
                await Client.LoginAsync();
                await Client.GetAccessTokenAsync("urn:xtr:valuation-api");
                await ExpectFailureAsync(() => Client.GetAccessTokenAsync("urn:xtr:valuation-api"), "reject restored secondary API scope");
                Check(Client.Session is null, "secondary scope expansion clears shared connection");
            }
            Console.WriteLine($"Passed {Checks} desktop protocol checks.");
        }

        private static DesktopAuthenticationClient CreateCombinedClient(FakeProvider server)
        {
            CustomerAuthenticationOptions Settings = Options();
            Settings.AdditionalResources.Add(new CustomerResourceOptions
            {
                Resource = "urn:xtr:valuation-api",
                ApiBaseAddress = new Uri("https://valuation.example.test/"),
                Scopes = new[] { "valuation.models.read", "valuation.plugins.read" }
            });
            return new DesktopAuthenticationClient(Settings, server, server.OpenBrowser);
        }

        private static CustomerAuthenticationOptions Options(CustomerProvider provider = CustomerProvider.MCS)
        {
            return new CustomerAuthenticationOptions
            {
                Provider = provider,
                ClientId = "test-desktop",
                Authority = new Uri(FakeProvider.Issuer),
                ApiBaseAddress = new Uri("https://api.example.test/")
            };
        }

        private static DesktopAuthenticationClient CreateClient(FakeProvider server, CustomerProvider provider = CustomerProvider.MCS)
        {
            return new DesktopAuthenticationClient(Options(provider), server, server.OpenBrowser)
            {
                LoginTimeout = TimeSpan.FromSeconds(10)
            };
        }

        private static async Task ExpectFailureAsync(Func<Task> action, string name)
        {
            try
            {
                await action();
            }
            catch (Exception Exception) when (Exception is CustomerAuthenticationException or SecurityTokenException
                or Microsoft.IdentityModel.Protocols.OpenIdConnect.OpenIdConnectProtocolException
                or OperationCanceledException or HttpRequestException or ArgumentException)
            {
                Check(true, name);
                return;
            }
            throw new InvalidOperationException("Expected failure: " + name);
        }

        private static void Check(bool condition, string name)
        {
            if (!condition)
            {
                throw new InvalidOperationException(name);
            }
            Checks++;
        }
    }

    internal sealed class FakeProvider : HttpMessageHandler
    {
        internal const string Issuer = "https://issuer.example.test/";
        internal const string Subject = "11111111-1111-1111-1111-111111111111";
        private readonly RSA SigningKey = RSA.Create(2048);
        private readonly RSA OtherKey = RSA.Create(2048);
        private string Nonce = string.Empty;
        private string Challenge = string.Empty;
        private string Redirect = string.Empty;
        internal bool PkceVerified;
        internal bool CallbackRejectedBadState;
        internal bool ForeignMetadata;
        internal bool DenyConsent;
        internal int TokenCount;
        internal int BrowserCount;
        internal string[] AuthorizationResources = Array.Empty<string>();
        internal string[] AuthorizationScopes = Array.Empty<string>();
        internal bool ValidRefreshSequence = true;
        internal string? RejectedResource;
        internal bool NarrowInitialScopes;
        internal bool NarrowFirstValuationScopes;
        private int ValuationResponses;
        internal int RefreshCount;
        internal int AccessLifetime = 300;
        internal long ConnectionExpiry = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds();
        internal string? RevokedToken;
        internal string? IdentityFailure;
        internal string? RefreshFailure;

        internal void OpenBrowser(Uri address)
        {
            BrowserCount++;
            AuthorizationResources = address.Query.TrimStart('?').Split('&').Where(Item => Item.StartsWith("resource="))
                .Select(Item => Uri.UnescapeDataString(Item.Split('=', 2)[1])).ToArray();
            Dictionary<string, string> Query = ParseForm(address.Query.TrimStart('?'));
            AuthorizationScopes = Query["scope"].Split(' ');
            Nonce = Query["nonce"];
            Challenge = Query["code_challenge"];
            Redirect = Query["redirect_uri"];
            _ = Task.Run(async () =>
            {
                using HttpClient Browser = new HttpClient(new HttpClientHandler { UseProxy = false })
                {
                    Timeout = TimeSpan.FromSeconds(5)
                };
                using HttpResponseMessage Rejected = await Browser.GetAsync(Redirect + "?code=wrong&state=incorrect");
                CallbackRejectedBadState = Rejected.StatusCode == HttpStatusCode.BadRequest;
                string Response = DenyConsent ? "error=access_denied" : "code=test-code";
                using HttpResponseMessage Accepted = await Browser.GetAsync(Redirect + "?" + Response + "&state=" + Query["state"]);
                Accepted.EnsureSuccessStatusCode();
            });
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string Path = request.RequestUri!.AbsolutePath;
            if (Path == "/.well-known/openid-configuration")
            {
                return Json(new
                {
                    issuer = Issuer,
                    authorization_endpoint = Issuer + "connect/authorize",
                    token_endpoint = (ForeignMetadata ? "https://foreign.example/" : Issuer) + "connect/token",
                    revocation_endpoint = Issuer + "connect/revoke",
                    jwks_uri = Issuer + "keys",
                    id_token_signing_alg_values_supported = new[] { "RS256" }
                });
            }
            if (Path == "/keys")
            {
                RSAParameters Key = SigningKey.ExportParameters(false);
                return Json(new { keys = new[] { new { kty = "RSA", kid = "test-key", use = "sig", alg = "RS256",
                    n = Base64UrlEncoder.Encode(Key.Modulus), e = Base64UrlEncoder.Encode(Key.Exponent) } } });
            }
            Dictionary<string, string> Form = ParseForm(await request.Content!.ReadAsStringAsync(cancellationToken));
            if (Path == "/connect/revoke")
            {
                RevokedToken = Form["token"];
                return new HttpResponseMessage(HttpStatusCode.OK);
            }
            if (Form.TryGetValue("resource", out string? Target) && Target == RejectedResource)
            {
                HttpResponseMessage Error = Json(new { error = "invalid_target" });
                Error.StatusCode = HttpStatusCode.BadRequest;
                return Error;
            }
            TokenCount++;
            bool IsRefresh = Form["grant_type"] == "refresh_token";
            if (!IsRefresh && Form.ContainsKey("scope"))
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("{\"error\":\"invalid_request\"}") };
            }
            if (IsRefresh)
            {
                RefreshCount++;
                ValidRefreshSequence &= Form["refresh_token"] == "refresh-" + (TokenCount - 1);
                if (RefreshFailure == "transport")
                {
                    throw new HttpRequestException("Simulated lost response");
                }
                if (RefreshFailure == "duplicate")
                {
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"access_token\":\"a\",\"access_token\":\"b\"}") };
                }
                if (RefreshFailure == "invalid_grant")
                {
                    HttpResponseMessage Error = Json(new { error = "invalid_grant" });
                    Error.StatusCode = HttpStatusCode.BadRequest;
                    return Error;
                }
            }
            else
            {
                PkceVerified = Form["redirect_uri"] == Redirect && Form["code"] == "test-code"
                    && Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(Form["code_verifier"]))) == Challenge;
            }
            string[] ResponseScopes = AuthorizationScopes.Where(Scope => CustomerAuthenticationOptions.IsProtocolScope(Scope)
                || Scope.StartsWith(Form.GetValueOrDefault("resource") == "urn:xtr:valuation-api" ? "valuation." : "auth.")).ToArray();
            if (!IsRefresh && NarrowInitialScopes)
            {
                ResponseScopes = ResponseScopes.Where(Scope => Scope != "auth.organizations.read").ToArray();
            }
            if (Form.GetValueOrDefault("resource") == "urn:xtr:valuation-api" && ++ValuationResponses == 1 && NarrowFirstValuationScopes)
            {
                ResponseScopes = ResponseScopes.Where(Scope => Scope != "valuation.plugins.read").ToArray();
            }
            Dictionary<string, object> Tokens = new Dictionary<string, object>
            {
                ["access_token"] = "access-" + TokenCount,
                ["token_type"] = "Bearer",
                ["scope"] = string.Join(" ", ResponseScopes),
                ["expires_in"] = AccessLifetime,
                ["connection_expires_at"] = ConnectionExpiry,
                ["refresh_token"] = RefreshFailure == "same_refresh" ? "refresh-1" : "refresh-" + TokenCount
            };
            if (RefreshFailure == "missing_refresh")
            {
                Tokens.Remove("refresh_token");
            }
            if (IdentityFailure != "missing_id")
            {
                string Failure = IsRefresh ? RefreshFailure ?? string.Empty : IdentityFailure ?? string.Empty;
                List<Claim> Claims = new List<Claim>
                {
                    new Claim("sub", Failure == "subject" ? Guid.NewGuid().ToString() : Subject),
                    new Claim("name", "Test User")
                };
                if (!IsRefresh || Failure == "nonce")
                {
                    Claims.Add(new Claim("nonce", Failure == "nonce" ? "wrong" : Nonce));
                }
                DateTime Now = DateTime.UtcNow;
                SecurityTokenDescriptor Descriptor = new SecurityTokenDescriptor
                {
                    Issuer = Failure == "issuer" ? "https://wrong.example/" : Issuer,
                    Audience = Failure == "audience" ? "wrong-client" : "test-desktop",
                    Subject = new ClaimsIdentity(Claims),
                    IssuedAt = Now,
                    NotBefore = Now.AddMinutes(-10),
                    Expires = Failure == "expired" ? Now.AddMinutes(-5) : Now.AddMinutes(5),
                    SigningCredentials = new SigningCredentials(new RsaSecurityKey(Failure == "signature" ? OtherKey : SigningKey)
                    {
                        KeyId = "test-key"
                    }, SecurityAlgorithms.RsaSha256)
                };
                JwtSecurityTokenHandler Handler = new JwtSecurityTokenHandler();
                Tokens["id_token"] = Handler.WriteToken(Handler.CreateToken(Descriptor));
            }
            return Json(Tokens);
        }

        private static Dictionary<string, string> ParseForm(string body)
        {
            return body.Split('&').Select(Item => Item.Split('=', 2)).GroupBy(Pair => Pair[0]).Select(Group => Group.First()).ToDictionary(
                Pair => Uri.UnescapeDataString(Pair[0].Replace('+', ' ')),
                Pair => Uri.UnescapeDataString(Pair[1].Replace('+', ' ')));
        }

        private static HttpResponseMessage Json(object value)
        {
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json")
            };
        }
    }
}
