using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using XTR.Identity;
using XTR.Identity.BlazorServer;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

internal static class Program
{
    private static int Checks;

    private static async Task Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--simulation")
        {
            await CheckSimulationAsync(new Uri(args[1]));
            Console.WriteLine($"Passed {Checks} local HTTP simulation checks.");
            return;
        }
        foreach (IdentityProvider Provider in new[] { IdentityProvider.MCS, IdentityProvider.XTR })
        {
            CheckProviderPresets(Provider);
            await CheckApiAsync(Provider);
            await CheckWorkloadAsync(Provider);
            await CheckRefreshAsync(Provider);
            await CheckRefreshIdentityAsync(Provider);
            await CheckWebHostAsync(Provider);
            await CheckWebHostAsync(Provider, true);
            await CheckDiscoveryEndpointsAsync(Provider);
        }
        await CheckWebHostAsync(IdentityProvider.MCS, combined: true);
        await CheckWebHostAsync(IdentityProvider.MCS, narrowed: true);
        await CheckCombinedResourcesAsync();
        await CheckStoreAsync();
        Console.WriteLine($"Passed {Checks} shared/server checks.");
    }

    private static async Task CheckCombinedResourcesAsync()
    {
        XtrIdentityOptions Settings = Options(IdentityProvider.MCS);
        Settings.AdditionalResources.Add(new IdentityResourceOptions
        {
            Resource = "urn:xtr:valuation-api",
            ApiBaseAddress = new Uri("https://valuation.example/"),
            Scopes = new[] { "valuation.models.read" }
        });
        Settings.Validate();
        Check(Settings.GetResources().Length == 2 && Settings.GetScopes().Contains("valuation.models.read"), "combined startup configuration");
        using MemoryIdentitySessionStore Store = new MemoryIdentitySessionStore();
        AuthenticationTicket Ticket = TicketFor("combined-session");
        Ticket.Properties.StoreTokens(new[]
        {
            new AuthenticationToken { Name = "access_token", Value = "expired" },
            new AuthenticationToken { Name = "expires_at", Value = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O") },
            new AuthenticationToken { Name = "refresh_token", Value = "combined-refresh-0" }
        });
        await Store.StoreAsync(Ticket);
        using CombinedHandler Handler = new CombinedHandler();
        OpenIdConnectOptions Oidc = new OpenIdConnectOptions
        {
            ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(new OpenIdConnectConfiguration
            {
                Issuer = Settings.GetAuthority().AbsoluteUri,
                TokenEndpoint = new Uri(Settings.GetAuthority(), "connect/token").AbsoluteUri,
                RevocationEndpoint = new Uri(Settings.GetAuthority(), "connect/revoke").AbsoluteUri
            })
        };
        IdentityServerConnection Connection = new IdentityServerConnection(Store, new State(Ticket.Principal), new HttpContextAccessor(),
            new Clients(Handler), new Monitor(Oidc), Settings);
        string[] Results = await Task.WhenAll(Enumerable.Range(0, 24).Select(Index =>
            Connection.GetAccessTokenAsync(Index % 2 == 0 ? Settings.Resource : "urn:xtr:valuation-api")));
        Check(Handler.Refreshes == 2 && Handler.ValidSequence, "server serializes refresh across API resources");
        Check(Results.Where((_, Index) => Index % 2 == 0).All(Value => Value.StartsWith("urn:xtr:authentication-api"))
            && Results.Where((_, Index) => Index % 2 == 1).All(Value => Value.StartsWith("urn:xtr:valuation-api")),
            "server caches tokens by resource");
        Check((await Store.RetrieveConnectionAsync("combined-session"))!.Properties.ExpiresUtc == Ticket.Properties.ExpiresUtc,
            "combined refresh cannot extend absolute expiry");
        await ThrowsAsync<ArgumentException>(() => Connection.GetAccessTokenAsync("urn:unconfigured"));
        using IdentityApiClientTransport Transport = new IdentityApiClientTransport();
        using HttpClient Http = new HttpClient(Transport);
        IdentityApiClient Api = new IdentityApiClient(Http, Settings, Connection, "urn:xtr:valuation-api");
        using HttpResponseMessage Response = await Api.SendAsync(new HttpRequestMessage(HttpMethod.Get, "api/Models"));
        Check(Transport.LastHost == "valuation.example" && Transport.LastToken!.StartsWith("urn:xtr:valuation-api"), "API destination receives matching resource token");
        await ThrowsAsync<ArgumentException>(() => Api.SendAsync(new HttpRequestMessage(HttpMethod.Get, "https://api.example/api/Models")));
        await Connection.SignOutAsync();
        await ThrowsAsync<XtrIdentityException>(() => Connection.GetAccessTokenAsync("urn:xtr:valuation-api"));

        await Store.StoreAsync(Ticket);
        Handler.Refreshes = 0;
        Handler.RejectValuation = true;
        await ThrowsAsync<XtrIdentityException>(() => Connection.GetAccessTokenAsync("urn:xtr:valuation-api"));
        Check(await Store.RetrieveConnectionAsync("combined-session") is not null, "server preserves family after explicit invalid_target");
        Check((await Connection.GetAccessTokenAsync()).StartsWith(Settings.Resource) && Handler.ValidSequence,
            "unaffected API renews after target rejection");
        await Connection.DisconnectAsync();
        Check(Handler.Revoked == "combined-refresh-1" && await Store.RetrieveConnectionAsync("combined-session") is null,
            "server disconnect revokes one shared family");
    }

    private sealed class CombinedHandler : HttpMessageHandler
    {
        internal int Refreshes;
        internal bool ValidSequence = true;
        internal bool RejectValuation;
        internal string? Revoked;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Dictionary<string, string> Form = (await request.Content!.ReadAsStringAsync(cancellationToken)).Split('&')
                .Select(Item => Item.Split('=', 2)).ToDictionary(Item => Uri.UnescapeDataString(Item[0]), Item => Uri.UnescapeDataString(Item[1]));
            if (request.RequestUri!.AbsolutePath.EndsWith("revoke"))
            {
                Revoked = Form["token"];
                return new HttpResponseMessage(HttpStatusCode.OK);
            }
            string Resource = Form["resource"];
            if (RejectValuation && Resource == "urn:xtr:valuation-api")
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = JsonContent.Create(new { error = "invalid_target" }) };
            }
            ValidSequence &= Form["refresh_token"] == "combined-refresh-" + Refreshes;
            Refreshes++;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    access_token = Resource + ":access-" + Refreshes,
                    refresh_token = "combined-refresh-" + Refreshes,
                    token_type = "Bearer",
                    expires_in = 300,
                    scope = "openid profile offline_access " + (Resource == "urn:xtr:valuation-api" ? "valuation.models.read" : "auth.profile.read auth.organizations.read")
                })
            };
        }
    }

    private sealed class IdentityApiClientTransport : HttpMessageHandler
    {
        internal string? LastHost;
        internal string? LastToken;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastHost = request.RequestUri!.Host;
            LastToken = request.Headers.Authorization?.Parameter;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    private static async Task CheckWorkloadAsync(IdentityProvider provider)
    {
        string Key = "xtr_wk_" + new string('A', 20) + "-_." + new string('b', 43);
        Guid Organization = Guid.NewGuid();
        using WorkloadTransport Handler = new WorkloadTransport();
        using HttpClient Http = new HttpClient(Handler);
        WorkloadApiClient Client = new WorkloadApiClient(provider, Key, null, Http);
        using HttpRequestMessage Request = new HttpRequestMessage(HttpMethod.Get, "api/Authentication/RequestContext");
        using HttpResponseMessage Response = await Client.SendAsync(Request, Organization);
        Uri ProviderBase = new XtrIdentityOptions { Provider = provider }.GetApiBaseAddress();
        Check(Handler.Destination == new Uri(ProviderBase, "api/Authentication/RequestContext"),
            "workload provider destination");
        Check(Handler.Authorization == "XTR-Workload " + Key && Handler.Organization == Organization.ToString("D"),
            "workload key and target organization");
        Check(Request.Headers.Authorization is null && !Client.ToString()!.Contains(Key), "workload key removed after send");

        Uri BaseAddress = new Uri("https://workload.example/api/");
        Client = new WorkloadApiClient(provider, Key, BaseAddress, Http);
        foreach (string Invalid in new[] { "", Key + "\n", Key[..^1], Key + "x", Key[..^1] + "+", "Bearer " + Key })
        {
            CheckInvalidWorkload(provider, Invalid, null);
        }

        string[] InvalidAddresses = { "http://api.example/", "https://user@api.example/", "https://api.example/base", "https://api.example/?q=/" };
        foreach (string Invalid in InvalidAddresses)
        {
            CheckInvalidWorkload(provider, Key, new Uri(Invalid));
        }
        CheckInvalidWorkload(IdentityProvider.Unspecified, Key, BaseAddress);

        foreach (string Path in new[] { "https://other.example/", "//other.example", "/root", "../escape", "%2e%2e/escape", "a%5cb", "a#fragment" })
        {
            using HttpRequestMessage UnsafeRequest = new HttpRequestMessage(HttpMethod.Get, Path);
            await ThrowsAsync<ArgumentException>(() => Client.SendAsync(UnsafeRequest, Organization));
            Check(UnsafeRequest.Headers.Authorization is null, "unsafe request never receives workload key");
        }
        foreach (string Header in new[] { "Authorization", "Mcs-Organization-ID", "Host" })
        {
            using HttpRequestMessage Override = new HttpRequestMessage(HttpMethod.Get, "test");
            Override.Headers.TryAddWithoutValidation(Header, "override");
            await ThrowsAsync<ArgumentException>(() => Client.SendAsync(Override, Organization));
        }
        using HttpRequestMessage MissingOrganization = new HttpRequestMessage(HttpMethod.Get, "test");
        await ThrowsAsync<ArgumentException>(() => Client.SendAsync(MissingOrganization, Guid.Empty));
        Check(Handler.Count == 1, "invalid workload requests rejected before transport");

        Handler.Status = HttpStatusCode.TemporaryRedirect;
        using HttpRequestMessage Redirect = new HttpRequestMessage(HttpMethod.Post, "test");
        await ThrowsAsync<XtrIdentityException>(() => Client.SendAsync(Redirect, Organization));
        Check(Redirect.Headers.Authorization is null && Handler.Count == 2, "workload redirect rejected and key removed");

        Guid OtherOrganization = Guid.NewGuid();
        Handler.Status = HttpStatusCode.Unauthorized;
        using HttpRequestMessage Write = new HttpRequestMessage(HttpMethod.Post, "jobs?limit=5");
        using HttpResponseMessage Denied = await Client.SendAsync(Write, OtherOrganization);
        Check(Handler.Destination == new Uri(BaseAddress, "jobs?limit=5") && Handler.Organization == OtherOrganization.ToString("D"),
            "explicit workload API base and per-request organization");
        Check(Denied.StatusCode == HttpStatusCode.Unauthorized && Handler.Count == 3, "no workload refresh or write replay");

        using HttpRequestMessage Cancelled = new HttpRequestMessage(HttpMethod.Get, "jobs");
        CancellationToken Cancellation = new CancellationToken(true);
        await ThrowsAsync<OperationCanceledException>(() => Client.SendAsync(Cancelled, Organization, Cancellation));
        Check(Cancelled.Headers.Authorization is null, "removed workload key on cancellation");
    }

    private static void CheckInvalidWorkload(IdentityProvider provider, string apiKey, Uri? address)
    {
        try
        {
            _ = new WorkloadApiClient(provider, apiKey, address);
            throw new Exception("Accepted invalid workload configuration.");
        }
        catch (ArgumentException Error)
        {
            Check(!Error.Message.Contains("xtr_wk_"), "invalid workload configuration redacted");
        }
    }

    private sealed class WorkloadTransport : HttpMessageHandler
    {
        internal int Count;
        internal Uri? Destination;
        internal string? Authorization;
        internal string? Organization;
        internal HttpStatusCode Status = HttpStatusCode.OK;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Count++;
            Destination = request.RequestUri;
            Authorization = request.Headers.Authorization?.ToString();
            Organization = request.Headers.GetValues("MCS-Organization-Id").Single();
            return Task.FromResult(new HttpResponseMessage(Status));
        }
    }

    private static void CheckProviderPresets(IdentityProvider provider)
    {
        XtrIdentityOptions Settings = new XtrIdentityOptions
        {
            Provider = provider,
            ClientId = "provider-preset-fixture"
        };
        Settings.Validate();
        string ExpectedIssuer = provider == IdentityProvider.MCS
            ? "https://mcsaccount.azurewebsites.net/"
            : "https://xtraccountserver-bah0h5bqfbb5cje8.centralus-01.azurewebsites.net/";
        string ExpectedApi = provider == IdentityProvider.MCS
            ? "https://mooreauthenticationapi.azurewebsites.net/"
            : "https://authenticationapi20260323130653-cvdjgqh9ffdqcpaz.centralus-01.azurewebsites.net/";
        Check(Settings.GetAuthority().AbsoluteUri == ExpectedIssuer, "provider issuer preset");
        Check(Settings.GetApiBaseAddress().AbsoluteUri == ExpectedApi, "provider API preset");
        Check(Settings.Resource == "urn:xtr:authentication-api", "shared resource identifier");
        Check(Settings.Scopes.SequenceEqual(new[]
        {
            "openid", "profile", "offline_access", "auth.profile.read", "auth.organizations.read"
        }), "shared default scopes");
        foreach (IdentityProvider Invalid in new[] { IdentityProvider.Unspecified, (IdentityProvider)999 })
        {
            Settings.Provider = Invalid;
            bool Rejected = false;
            try
            {
                Settings.GetAuthority();
            }
            catch (ArgumentException)
            {
                Rejected = true;
            }
            Check(Rejected, "invalid provider cannot fall back to XTR issuer");
            Rejected = false;
            try
            {
                Settings.GetApiBaseAddress();
            }
            catch (ArgumentException)
            {
                Rejected = true;
            }
            Check(Rejected, "invalid provider cannot fall back to XTR API");
        }
    }

    private static async Task CheckSimulationAsync(Uri simulation)
    {
        if (!simulation.IsLoopback || simulation.Scheme != "http")
        {
            throw new ArgumentException("The test simulation must be local HTTP.");
        }
        foreach (IdentityProvider Provider in new[] { IdentityProvider.MCS, IdentityProvider.XTR })
        {
            using HttpClient Http = new HttpClient(new SimulationTransport(simulation));
            IdentityApiClient Api = new IdentityApiClient(Http, Options(Provider), new Tokens());
            Check((await Api.GetMeAsync()).DisplayName == "Fixture User", "HTTP profile deserialization");
            Guid Id = (await Api.GetOrganizationsAsync()).Items.Single().OrganizationId;
            Check((await Api.GetAccessAsync(Id)).OrganizationId == Id, "HTTP bearer and organization headers");
            await ThrowsAsync<HttpRequestException>(() => Api.GetAccessAsync(Guid.NewGuid()));
        }
    }

    private static XtrIdentityOptions Options(IdentityProvider provider)
    {
        return new XtrIdentityOptions
        {
            Provider = provider,
            ClientId = "fixture-client",
            Authority = new Uri("https://issuer.example/"),
            ApiBaseAddress = new Uri("https://api.example/")
        };
    }

    private static async Task CheckApiAsync(IdentityProvider provider)
    {
        Guid Organization = Guid.NewGuid();
        ApiHandler Handler = new ApiHandler(Organization);
        using HttpClient Http = new HttpClient(Handler);
        IdentityApiClient Api = new IdentityApiClient(Http, Options(provider), new Tokens());
        Check((await Api.GetMeAsync()).Subject == "fixture-subject", "profile contract");
        Check((await Api.GetOrganizationsAsync()).Items.Single().OrganizationId == Organization, "organization contract");
        await Api.GetOrganizationAsync(Organization);
        Check(Handler.Organization == Organization.ToString("D"), "explicit organization header");
        await Api.GetAccessAsync(Organization);
        await Api.GetApplicationsAsync(Organization);
        await Api.GetEntitlementsAsync(Organization);
        await Api.GetGroupsAsync(Organization);
        List<IdentityUser> Users = new List<IdentityUser>();
        await foreach (IdentityUser User in Api.EnumerateUsersAsync(Organization))
        {
            Users.Add(User);
        }
        Check(Users.Count == 2, "directory pagination");
        await ThrowsAsync<ArgumentException>(() => Api.SendAsync(new HttpRequestMessage(HttpMethod.Get, "https://evil.example/")));
        await ThrowsAsync<ArgumentException>(() => Api.GetOrganizationAsync(Guid.Empty));
        Handler.Status = HttpStatusCode.Forbidden;
        await ThrowsAsync<HttpRequestException>(() => Api.GetMeAsync());
        Handler.Status = HttpStatusCode.Unauthorized;
        await ThrowsAsync<HttpRequestException>(() => Api.GetMeAsync());
        Handler.Status = HttpStatusCode.Redirect;
        await ThrowsAsync<XtrIdentityException>(() => Api.GetMeAsync());
        XtrIdentityOptions Other = Options(provider);
        Other.Resource = "urn:xtr:valuation-api";
        Other.Scopes = new[] { "openid", "profile", "offline_access", "valuation.models.read" };
        await ThrowsAsync<InvalidOperationException>(() => new IdentityApiClient(Http, Other, new Tokens()).GetMeAsync());
        XtrIdentityOptions Invalid = new XtrIdentityOptions { ClientId = "fixture-client" };
        try
        {
            Invalid.Validate();
            throw new Exception("Missing provider accepted.");
        }
        catch (ArgumentException)
        {
            Checks++;
        }
    }

    private static async Task CheckRefreshAsync(IdentityProvider provider)
    {
        using MemoryIdentitySessionStore Store = new MemoryIdentitySessionStore();
        AuthenticationTicket Ticket = TicketFor("refresh-session");
        await Store.StoreAsync(Ticket);
        RefreshHandler Handler = new RefreshHandler();
        OpenIdConnectOptions Oidc = new OpenIdConnectOptions
        {
            ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(new OpenIdConnectConfiguration
            {
                Issuer = "https://issuer.example/",
                TokenEndpoint = "https://issuer.example/connect/token",
                RevocationEndpoint = "https://issuer.example/connect/revoke"
            })
        };
        IdentityServerConnection Connection = new IdentityServerConnection(Store, new State(Ticket.Principal), new HttpContextAccessor(),
            new Clients(Handler), new Monitor(Oidc), Options(provider));
        string[] Results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Connection.GetAccessTokenAsync()));
        Check(Handler.Refreshes == 1 && Results.All(Value => Value == "access-rotated"), "single-flight refresh");
        AuthenticationTicket Updated = (await Store.RetrieveConnectionAsync("refresh-session"))!;
        Check(Updated.Properties.GetTokenValue("refresh_token") == "refresh-rotated", "rotation persisted");
        Check(Updated.Properties.ExpiresUtc == Ticket.Properties.ExpiresUtc, "absolute expiry does not slide");
        Handler.Status = HttpStatusCode.ServiceUnavailable;
        await ThrowsAsync<XtrIdentityException>(() => Connection.DisconnectAsync());
        Check(await Store.RetrieveConnectionAsync("refresh-session") is not null, "failed revoke retains session");
        Handler.Status = HttpStatusCode.OK;
        await Connection.DisconnectAsync();
        Check(await Store.RetrieveConnectionAsync("refresh-session") is null && Handler.Revocations == 2, "disconnect clears only after revoke");

        await Store.StoreAsync(Ticket);
        Handler.ThrowAfterCommit = true;
        await ThrowsAsync<XtrIdentityException>(() => Connection.GetAccessTokenAsync());
        Check(await Store.RetrieveConnectionAsync("refresh-session") is null, "uncertain refresh cannot reuse token");
        await ThrowsAsync<XtrIdentityException>(() => Connection.GetAccessTokenAsync());
        Check(Handler.Refreshes == 2, "uncertain refresh never retried");
    }

    private static async Task CheckWebHostAsync(IdentityProvider provider, bool coexist = false, bool combined = false, bool narrowed = false)
    {
        WebApplicationBuilder Builder = WebApplication.CreateBuilder();
        Builder.WebHost.UseTestServer();
        Builder.Logging.ClearProviders();
        Builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        if (coexist)
        {
            Builder.Services.AddAuthentication("Host.Cookie").AddCookie("Host.Cookie");
            Builder.Services.AddScoped<AuthenticationStateProvider>(_ => new State(new ClaimsPrincipal(new ClaimsIdentity(
                new[] { new Claim("sub", "host-user") }, "Host.Cookie"))));
        }
        Builder.Services.AddXtrIdentity(Options =>
        {
            Options.Provider = provider;
            Options.ClientId = "fixture-client";
            Options.Authority = new Uri("https://issuer.example/");
            Options.ApiBaseAddress = new Uri("https://api.example/");
            if (combined)
            {
                Options.AdditionalResources.Add(new IdentityResourceOptions
                {
                    Resource = "urn:xtr:valuation-api",
                    ApiBaseAddress = new Uri("https://valuation.example/"),
                    Scopes = new[] { "valuation.models.read" }
                });
            }
        });
        using RSA SigningRsa = RSA.Create(2048);
        RsaSecurityKey SigningKey = new RsaSecurityKey(SigningRsa) { KeyId = "fixture-signing" };
        CodeExchangeHandler Exchange = new CodeExchangeHandler(SigningKey)
        {
            ResponseScope = narrowed ? "openid profile offline_access auth.profile.read" : null
        };
        Builder.Services.Configure<OpenIdConnectOptions>(XtrIdentityDefaults.OidcScheme, Options =>
        {
            Options.Backchannel = new HttpClient(Exchange, false);
            Options.Configuration = new OpenIdConnectConfiguration
            {
                Issuer = "https://issuer.example/",
                AuthorizationEndpoint = "https://issuer.example/connect/authorize",
                TokenEndpoint = "https://issuer.example/connect/token",
                SigningKeys = { SigningKey }
            };
        });
        await using WebApplication App = Builder.Build();
        if (coexist)
        {
            App.UsePathBase("/nested");
        }
        App.UseAuthentication();
        App.UseAuthorization();
        App.UseAntiforgery();
        App.MapXtrIdentity();
        await App.StartAsync();
        using HttpClient Http = App.GetTestClient();
        Http.BaseAddress = new Uri(coexist ? "https://app.example/nested/" : "https://app.example/");
        using HttpResponseMessage Page = await Http.GetAsync("customer-auth");
        Check(Page.StatusCode == HttpStatusCode.OK && (await Page.Content.ReadAsStringAsync()).Contains("Sign in"), "default account UI");
        Check(Page.Headers.CacheControl?.NoStore == true, "no-store UI");
        using HttpResponseMessage Login = await Http.GetAsync("customer-auth/login?returnUrl=https://evil.example/");
        string Location = Login.Headers.Location!.OriginalString;
        Check(Location.StartsWith("https://issuer.example/connect/authorize?") && Location.Contains("code_challenge=")
            && Location.Contains("resource=urn%3Axtr%3Aauthentication-api"), "native OIDC code/PKCE/resource challenge");
        Check(!Location.Contains("evil.example"), "return URL is not accepted");
        Dictionary<string, Microsoft.Extensions.Primitives.StringValues> Parameters = QueryHelpers.ParseQuery(new Uri(Location).Query);
        if (combined)
        {
            Check(Parameters["resource"].Order().SequenceEqual(new[] { "urn:xtr:authentication-api", "urn:xtr:valuation-api" }),
                "server OIDC middleware emits repeated resources for one combined consent");
            Check(Parameters["scope"].ToString().Contains("valuation.models.read"), "server combined scope union");
        }
        Check(Parameters["redirect_uri"] == new Uri(Http.BaseAddress, "customer-auth/callback").AbsoluteUri,
            "OIDC callback respects PathBase");
        Exchange.Nonce = Parameters["nonce"]!;
        Exchange.Challenge = Parameters["code_challenge"]!;
        Http.DefaultRequestHeaders.Add("Cookie", string.Join("; ", Login.Headers.GetValues("Set-Cookie").Select(Value => Value.Split(';')[0])));
        using HttpResponseMessage Signin = await Http.GetAsync("customer-auth/callback?code=fixture-code&state=" + Uri.EscapeDataString(Parameters["state"]!));
        Check(Signin.StatusCode == HttpStatusCode.Redirect && !Signin.Headers.Location!.OriginalString.Contains("error="), "signed OIDC callback succeeds");
        string Cookie = Signin.Headers.GetValues("Set-Cookie").Single(Value => Value.StartsWith("XTR.Identity=")).Split(';')[0];
        Check(!Cookie.Contains("refresh-initial") && !Cookie.Contains("access-initial"), "cookie contains no tokens");
        Http.DefaultRequestHeaders.Remove("Cookie");
        Http.DefaultRequestHeaders.Add("Cookie", Cookie);
        using HttpResponseMessage Status = await Http.GetAsync("customer-auth/session");
        string Json = await Status.Content.ReadAsStringAsync();
        Check(Status.StatusCode == HttpStatusCode.OK && Json.Contains("\"authenticated\":true") && !Json.Contains("token"), "safe session endpoint");
        IIdentitySessionStore Store = App.Services.GetRequiredService<IIdentitySessionStore>();
        CookieAuthenticationOptions CookieOptions = App.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(XtrIdentityDefaults.CookieScheme);
        string CookieKey = CookieOptions.TicketDataFormat.Unprotect(Cookie.Split('=', 2)[1])!
            .Principal.FindFirst("Microsoft.AspNetCore.Authentication.Cookies-SessionId")!.Value;
        AuthenticationTicket OriginalTicket = (await Store.RetrieveAsync(CookieKey))!;
        string OriginalSession = OriginalTicket.Principal.FindFirst(XtrIdentityDefaults.SessionClaim)!.Value;
        if (narrowed)
        {
            Check(OriginalTicket.Properties.GetTokenValue("scope") == Exchange.ResponseScope, "initial granted scopes are retained in server ticket");
            OriginalTicket.Properties.UpdateTokenValue("expires_at", DateTimeOffset.UtcNow.AddSeconds(-1).ToString("O"));
            OriginalTicket.Properties.UpdateTokenValue("refresh_token", "combined-refresh-0");
            await Store.RenewConnectionAsync(OriginalSession, OriginalTicket);
            using CombinedHandler Expansion = new CombinedHandler();
            IdentityServerConnection NarrowedConnection = new IdentityServerConnection(Store, new State(OriginalTicket.Principal), new HttpContextAccessor(),
                new Clients(Expansion), App.Services.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>(), Options(provider));
            await ThrowsAsync<XtrIdentityException>(() => NarrowedConnection.GetAccessTokenAsync());
            Check(await Store.RetrieveConnectionAsync(OriginalSession) is null, "server rejects startup-approved scope absent from original grant");
            await App.StopAsync();
            return;
        }
        foreach (string Subject in new[] { "replacement-user", "next-callback-user" })
        {
            using HttpResponseMessage NewLogin = await Http.GetAsync("customer-auth/login");
            Dictionary<string, Microsoft.Extensions.Primitives.StringValues> NewParameters = QueryHelpers.ParseQuery(NewLogin.Headers.Location!.Query);
            Exchange.Reset(Subject);
            Exchange.Nonce = NewParameters["nonce"]!;
            Exchange.Challenge = NewParameters["code_challenge"]!;
            Http.DefaultRequestHeaders.Remove("Cookie");
            Http.DefaultRequestHeaders.Add("Cookie", Cookie + "; "
                + string.Join("; ", NewLogin.Headers.GetValues("Set-Cookie").Select(Value => Value.Split(';')[0])));
            using HttpResponseMessage NewCallback = await Http.GetAsync("customer-auth/callback?code=fixture-code&state="
                + Uri.EscapeDataString(NewParameters["state"]!));
            Check(NewCallback.StatusCode == HttpStatusCode.Redirect && !NewCallback.Headers.Location!.OriginalString.Contains("error="),
                "fresh OIDC callback replaces an existing signed-in cookie");
            Cookie = NewCallback.Headers.GetValues("Set-Cookie").Single(Value => Value.StartsWith("XTR.Identity=")).Split(';')[0];
            Http.DefaultRequestHeaders.Remove("Cookie");
            Http.DefaultRequestHeaders.Add("Cookie", Cookie);
            using HttpResponseMessage NewStatus = await Http.GetAsync("customer-auth/session");
            Check(NewStatus.StatusCode == HttpStatusCode.OK && (await NewStatus.Content.ReadAsStringAsync()).Contains(Subject),
                "reconnected session resolves the new account under host authentication");
            Check(await Store.RetrieveConnectionAsync(OriginalSession) is null, "old circuit connection remains terminal after replacement");
            IdentityServerConnection OldCircuit = new IdentityServerConnection(Store, new State(OriginalTicket.Principal), new HttpContextAccessor(),
                App.Services.GetRequiredService<IHttpClientFactory>(), App.Services.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>(), Options(provider));
            await ThrowsAsync<XtrIdentityException>(() => OldCircuit.GetAccessTokenAsync());
        }
        using HttpResponseMessage Logout = await Http.PostAsync("customer-auth/logout", new FormUrlEncodedContent(new Dictionary<string, string>()));
        Check(Logout.StatusCode == HttpStatusCode.BadRequest, "logout antiforgery required");
        using HttpResponseMessage Callback = await Http.GetAsync("customer-auth/callback?code=replay&state=untrusted");
        Check(Callback.StatusCode == HttpStatusCode.Redirect && Callback.Headers.Location!.OriginalString.Contains("error=signin_failed"), "invalid callback rejected");
        await App.StopAsync();
    }

    private static async Task CheckDiscoveryEndpointsAsync(IdentityProvider provider)
    {
        foreach (string Scenario in new[] { "metadata", "authorization", "token", "jwks", "valid" })
        {
            WebApplicationBuilder Builder = WebApplication.CreateBuilder();
            Builder.WebHost.UseTestServer();
            Builder.Logging.ClearProviders();
            Builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
            Builder.Services.AddXtrIdentity(Options =>
            {
                Options.Provider = provider;
                Options.ClientId = "fixture-client";
                Options.Authority = new Uri("https://issuer.example/");
                Options.ApiBaseAddress = new Uri("https://api.example/");
            });
            DiscoveryHandler Transport = new DiscoveryHandler(Scenario);
            Builder.Services.AddHttpClient(XtrIdentityDefaults.OidcBackchannel)
                .ConfigurePrimaryHttpMessageHandler(() => Transport);
            if (Scenario == "metadata")
            {
                Builder.Services.Configure<OpenIdConnectOptions>(XtrIdentityDefaults.OidcScheme,
                    Options => Options.MetadataAddress = "https://evil.example/.well-known/openid-configuration");
            }
            await using WebApplication App = Builder.Build();
            App.UseAuthentication();
            App.UseAuthorization();
            App.UseAntiforgery();
            App.MapXtrIdentity();
            await App.StartAsync();
            using HttpClient Http = App.GetTestClient();
            Http.BaseAddress = new Uri("https://app.example/");
            bool Rejected = false;
            try
            {
                using HttpResponseMessage Response = await Http.GetAsync("customer-auth/login");
                if (Scenario == "valid")
                {
                    Check(Response.Headers.Location?.Host == "issuer.example", "pinned discovery supports normal OIDC login");
                }
                else
                {
                    Rejected = Response.StatusCode >= HttpStatusCode.BadRequest;
                    Check(Response.Headers.Location?.Host != "evil.example", "untrusted authorization metadata never reaches the browser");
                }
            }
            catch (Exception Failure) when (Failure is XtrIdentityException or InvalidOperationException)
            {
                Rejected = true;
            }
            Check(Scenario == "valid" ? !Rejected : Rejected, "discovery endpoint validation: " + Scenario);
            Check(Transport.ForeignRequests == 0, "untrusted metadata/JWKS endpoints never reach the transport: " + Scenario);
            if (Scenario == "metadata")
            {
                Check(Transport.Requests == 0, "foreign metadata URI is rejected before any HTTP request");
            }
            await App.StopAsync();
        }
    }

    private static async Task CheckRefreshIdentityAsync(IdentityProvider provider)
    {
        using RSA Rsa = RSA.Create(2048);
        using RSA OtherRsa = RSA.Create(2048);
        RsaSecurityKey Key = new RsaSecurityKey(Rsa) { KeyId = "refresh-key" };
        RsaSecurityKey Other = new RsaSecurityKey(OtherRsa) { KeyId = "refresh-key" };
        foreach (string Scenario in new[] { "valid", "issuer", "audience", "signature", "expired", "nonce", "subject", "at_hash" })
        {
            using MemoryIdentitySessionStore Store = new MemoryIdentitySessionStore();
            AuthenticationTicket Ticket = TicketFor("identity-refresh");
            Ticket.Properties.Items["customer.nonce"] = "original-nonce";
            await Store.StoreAsync(Ticket);
            List<Claim> Claims = new List<Claim>
            {
                new Claim("sub", Scenario == "subject" ? "other-subject" : "fixture-subject"),
                new Claim("iat", DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64)
            };
            if (Scenario == "nonce")
            {
                Claims.Add(new Claim("nonce", "wrong-nonce"));
            }
            if (Scenario == "at_hash")
            {
                Claims.Add(new Claim("at_hash", "wrong-hash"));
            }
            JwtSecurityToken Token = new JwtSecurityToken(Scenario == "issuer" ? "https://wrong.example/" : "https://issuer.example/",
                Scenario == "audience" ? "other-client" : "fixture-client", Claims, DateTime.UtcNow.AddHours(-1),
                Scenario == "expired" ? DateTime.UtcNow.AddMinutes(-5) : DateTime.UtcNow.AddMinutes(5),
                new SigningCredentials(Scenario == "signature" ? Other : Key, SecurityAlgorithms.RsaSha256));
            RefreshHandler Handler = new RefreshHandler { IdentityToken = new JwtSecurityTokenHandler().WriteToken(Token) };
            OpenIdConnectOptions Oidc = new OpenIdConnectOptions
            {
                ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(new OpenIdConnectConfiguration
                {
                    Issuer = "https://issuer.example/",
                    TokenEndpoint = "https://issuer.example/connect/token",
                    SigningKeys = { Key }
                })
            };
            IdentityServerConnection Connection = new IdentityServerConnection(Store, new State(Ticket.Principal), new HttpContextAccessor(),
                new Clients(Handler), new Monitor(Oidc), Options(provider));
            if (Scenario == "valid")
            {
                Check(await Connection.GetAccessTokenAsync() == "access-rotated", "valid refreshed identity without nonce");
            }
            else
            {
                await ThrowsAsync<XtrIdentityException>(() => Connection.GetAccessTokenAsync());
                Check(await Store.RetrieveConnectionAsync("identity-refresh") is null, "invalid refreshed identity clears session: " + Scenario);
            }
        }
    }

    private static async Task CheckStoreAsync()
    {
        using MemoryIdentitySessionStore Store = new MemoryIdentitySessionStore();
        AuthenticationTicket Ticket = TicketFor("store-session");
        string CookieKey = await Store.StoreAsync(Ticket);
        Check(CookieKey != "store-session" && await Store.RetrieveAsync("store-session") is null
            && await Store.RetrieveConnectionAsync(CookieKey) is null, "cookie keys and immutable connection IDs are distinct namespaces");
        AuthenticationTicket Copy = (await Store.RetrieveConnectionAsync("store-session"))!;
        Copy.Properties.Items["changed"] = "true";
        Check(!(await Store.RetrieveConnectionAsync("store-session"))!.Properties.Items.ContainsKey("changed"), "session copies isolate mutations");
        await Store.RemoveConnectionAsync("store-session");
        await Store.RenewConnectionAsync("store-session", Copy);
        Check(await Store.RetrieveConnectionAsync("store-session") is null, "late renewal cannot resurrect logout");
        Ticket.Properties.ExpiresUtc = DateTimeOffset.UtcNow.AddSeconds(-1);
        await Store.StoreAsync(Ticket);
        Check(await Store.RetrieveConnectionAsync("store-session") is null, "absolute expiry enforced");
        AuthenticationTicket Old = TicketFor("old-circuit");
        string ReplacementCookie = await Store.StoreAsync(Old);
        AuthenticationTicket First = TicketFor("first-callback", "first-user");
        AuthenticationTicket Second = TicketFor("second-callback", "second-user");
        await using (IAsyncDisposable Lease = await Store.AcquireAsync("old-circuit"))
        {
            await Task.WhenAll(Task.Run(() => Store.RenewAsync(ReplacementCookie, First)), Task.Run(() => Store.RenewAsync(ReplacementCookie, Second)));
            Check(!await Store.RenewConnectionAsync("old-circuit", Old), "in-flight old refresh cannot resurrect a replaced connection");
        }
        AuthenticationTicket Current = (await Store.RetrieveAsync(ReplacementCookie))!;
        string CurrentId = Current.Principal.FindFirst(XtrIdentityDefaults.SessionClaim)!.Value;
        Check(await Store.RetrieveConnectionAsync("old-circuit") is null
            && (await Store.RetrieveConnectionAsync("first-callback") is null) != (await Store.RetrieveConnectionAsync("second-callback") is null),
            "overlapping cookie replacements leave exactly one immutable connection");
        Check((await Store.RetrieveConnectionAsync(CurrentId))!.Principal.FindFirst("sub")!.Value == Current.Principal.FindFirst("sub")!.Value,
            "cookie replacement maps to the same new principal as its immutable connection");
        await Store.RemoveAsync(ReplacementCookie);
        await Store.RenewAsync(ReplacementCookie, TicketFor("late-callback"));
        Check(await Store.RetrieveAsync(ReplacementCookie) is null && await Store.RetrieveConnectionAsync("late-callback") is null,
            "late cookie renewal cannot resurrect a logged-out ticket");
    }

    private static AuthenticationTicket TicketFor(string id, string subject = "fixture-subject")
    {
        ClaimsPrincipal Principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("sub", subject), new Claim("name", "Fixture"), new Claim(XtrIdentityDefaults.SessionClaim, id)
        }, XtrIdentityDefaults.CookieScheme, "name", "role"));
        AuthenticationProperties Properties = new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddHours(24) };
        Properties.StoreTokens(new[]
        {
            new AuthenticationToken { Name = "access_token", Value = "access-initial" },
            new AuthenticationToken { Name = "refresh_token", Value = "refresh-initial" },
            new AuthenticationToken { Name = "expires_at", Value = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O") }
        });
        return new AuthenticationTicket(Principal, Properties, XtrIdentityDefaults.CookieScheme);
    }

    private static void Check(bool condition, string name)
    {
        if (!condition)
        {
            throw new Exception(name);
        }
        Checks++;
    }

    private static async Task ThrowsAsync<T>(Func<Task> action) where T : Exception
    {
        try
        {
            await action();
        }
        catch (T)
        {
            Checks++;
            return;
        }
        throw new Exception("Expected " + typeof(T).Name);
    }

    private sealed class Tokens : IIdentityTokenProvider
    {
        public Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult("fixture-access");
        }
    }

    private sealed class SimulationTransport(Uri address) : DelegatingHandler(new HttpClientHandler { AllowAutoRedirect = false })
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // Test-only transport mapping: SDK origin validation happens before this local fixture rewrite.
            request.RequestUri = new Uri(address, request.RequestUri!.PathAndQuery.TrimStart('/'));
            return base.SendAsync(request, cancellationToken);
        }
    }

    private sealed class ApiHandler(Guid organization) : HttpMessageHandler
    {
        public string? Organization { get; private set; }
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Check(request.Headers.Authorization?.Parameter == "fixture-access", "access token attached");
            Organization = request.Headers.TryGetValues("MCS-Organization-Id", out IEnumerable<string>? Values) ? Values.Single() : null;
            object Body = request.RequestUri!.AbsolutePath.Split('/').Last() switch
            {
                "Me" => new IdentityProfile("fixture-subject", Guid.NewGuid(), "Test", "User", "Test User", null),
                "Organizations" => new IdentityPage<IdentityOrganization>(new[] { new IdentityOrganization(organization, "Test organization") }),
                "Organization" => new IdentityOrganization(organization, "Test organization"),
                "Access" => new IdentityAccess(organization, "authentication-api", new[] { "profile.read" }, DateTimeOffset.UtcNow),
                "Applications" => new IdentityPage<IdentityApplication>(Array.Empty<IdentityApplication>()),
                "Entitlements" => new IdentityPage<IdentityEntitlement>(Array.Empty<IdentityEntitlement>()),
                "Groups" => new IdentityPage<IdentityGroup>(Array.Empty<IdentityGroup>()),
                "Users" => new IdentityPage<IdentityUser>(new[] { new IdentityUser(Guid.NewGuid(), "Test", "User", "Test User") },
                    NextOffset: request.RequestUri.Query.Contains("offset=0") ? 50 : null),
                _ => throw new Exception("Unexpected API path.")
            };
            return Task.FromResult(new HttpResponseMessage(Status) { Content = JsonContent.Create(Body) });
        }
    }

    private sealed class RefreshHandler : HttpMessageHandler
    {
        public int Refreshes;
        public int Revocations;
        public bool ThrowAfterCommit;
        public string? IdentityToken;
        public HttpStatusCode Status = HttpStatusCode.OK;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("revoke"))
            {
                Interlocked.Increment(ref Revocations);
                return new HttpResponseMessage(Status);
            }
            Interlocked.Increment(ref Refreshes);
            await Task.Delay(30, cancellationToken);
            if (ThrowAfterCommit)
            {
                throw new HttpRequestException("Simulated response lost after commit.");
            }
            Dictionary<string, object> Body = new Dictionary<string, object>
            {
                ["access_token"] = "access-rotated", ["refresh_token"] = "refresh-rotated", ["token_type"] = "Bearer", ["expires_in"] = 300
            };
            if (IdentityToken is not null)
            {
                Body["id_token"] = IdentityToken;
            }
            return new HttpResponseMessage(Status)
            {
                Content = JsonContent.Create(Body)
            };
        }
    }

    private sealed class DiscoveryHandler : HttpMessageHandler
    {
        private readonly string Scenario;
        private readonly object Jwks;
        public int Requests;
        public int ForeignRequests;

        public DiscoveryHandler(string scenario)
        {
            Scenario = scenario;
            using RSA Key = RSA.Create(2048);
            RSAParameters Parameters = Key.ExportParameters(false);
            Jwks = new
            {
                keys = new[]
                {
                    new { kty = "RSA", use = "sig", kid = "discovery-fixture", n = Base64UrlEncoder.Encode(Parameters.Modulus),
                        e = Base64UrlEncoder.Encode(Parameters.Exponent) }
                }
            };
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            if (request.RequestUri!.Host != "issuer.example")
            {
                ForeignRequests++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest));
            }
            object Body = request.RequestUri.AbsolutePath.EndsWith("jwks", StringComparison.Ordinal) ? Jwks : new
            {
                issuer = "https://issuer.example/",
                authorization_endpoint = Scenario == "authorization" ? "https://evil.example/authorize" : "https://issuer.example/connect/authorize",
                token_endpoint = Scenario == "token" ? "https://evil.example/token" : "https://issuer.example/connect/token",
                jwks_uri = Scenario == "jwks" ? "https://evil.example/jwks" : "https://issuer.example/.well-known/jwks",
                response_types_supported = new[] { "code" },
                subject_types_supported = new[] { "public" },
                id_token_signing_alg_values_supported = new[] { "RS256" }
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Body) });
        }
    }

    private sealed class CodeExchangeHandler(SecurityKey key) : HttpMessageHandler
    {
        internal string? ResponseScope;
        public string Nonce = string.Empty;
        public string Challenge = string.Empty;
        private bool Redeemed;
        private string Subject = "fixture-subject";

        public void Reset(string subject)
        {
            Redeemed = false;
            Subject = subject;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Dictionary<string, Microsoft.Extensions.Primitives.StringValues> Form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken));
            Check(!Form.ContainsKey("scope"), "code exchange omits scope as required by OpenIddict");
            Check(Form["resource"].Count == 1 && Form["resource"] == "urn:xtr:authentication-api", "code exchange selects one API token");
            string ActualChallenge = Base64UrlEncoder.Encode(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(Form["code_verifier"]!)));
            if (Redeemed || Form["code"] != "fixture-code" || Form["client_id"] != "fixture-client" || ActualChallenge != Challenge)
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = JsonContent.Create(new { error = "invalid_grant" }) };
            }
            Redeemed = true;
            JwtSecurityToken Token = new JwtSecurityToken("https://issuer.example/", "fixture-client", new[]
            {
                new Claim("sub", Subject), new Claim("name", "Fixture User"), new Claim("nonce", Nonce),
                new Claim("iat", DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64)
            }, DateTime.UtcNow.AddSeconds(-5), DateTime.UtcNow.AddMinutes(5), new SigningCredentials(key, SecurityAlgorithms.RsaSha256));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    access_token = "access-initial",
                    refresh_token = "refresh-initial",
                    scope = ResponseScope,
                    id_token = new JwtSecurityTokenHandler().WriteToken(Token),
                    expires_in = 300,
                    connection_expires_at = DateTimeOffset.UtcNow.AddHours(24).ToUnixTimeSeconds(),
                    token_type = "Bearer"
                })
            };
        }
    }

    private sealed class Clients(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            return new HttpClient(handler, false);
        }
    }

    private sealed class State(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync()
        {
            return Task.FromResult(new AuthenticationState(principal));
        }
    }

    private sealed class Monitor(OpenIdConnectOptions options) : IOptionsMonitor<OpenIdConnectOptions>
    {
        public OpenIdConnectOptions CurrentValue => options;
        public OpenIdConnectOptions Get(string? name)
        {
            return options;
        }
        public IDisposable? OnChange(Action<OpenIdConnectOptions, string?> listener)
        {
            return null;
        }
    }
}
