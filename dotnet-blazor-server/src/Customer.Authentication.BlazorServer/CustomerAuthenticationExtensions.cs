using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Customer.Authentication.BlazorServer
{
    public static class CustomerAuthenticationDefaults
    {
        public const string CookieScheme = "Customer.Cookie";
        public const string OidcScheme = "Customer.Oidc";
        public const string Backchannel = "Customer.Backchannel";
        public const string OidcBackchannel = "Customer.OidcBackchannel";
        public const string SessionClaim = "customer_session";
        public const string RoutePrefix = "/customer-auth";
    }

    public static class CustomerAuthenticationExtensions
    {
        public static IServiceCollection AddCustomerAuthentication(
            this IServiceCollection services,
            Action<CustomerAuthenticationOptions> configure)
        {
            CustomerAuthenticationOptions Options = new CustomerAuthenticationOptions();
            configure(Options);
            Options.Validate();
            services.AddSingleton(Options);
            services.AddHttpContextAccessor();
            services.AddAntiforgery();
            services.AddAuthorization();
            services.AddCascadingAuthenticationState();
            services.TryAddScoped<AuthenticationStateProvider, ServerAuthenticationStateProvider>();
            services.TryAddSingleton<ICustomerSessionStore, MemoryCustomerSessionStore>();
            services.AddScoped<CustomerServerConnection>();
            services.AddScoped<ICustomerTokenProvider>(Provider => Provider.GetRequiredService<CustomerServerConnection>());
            services.AddHttpClient(CustomerAuthenticationDefaults.Backchannel, Client => Client.Timeout = TimeSpan.FromSeconds(30))
                .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
            services.AddTransient<CustomerIssuerBackchannelHandler>();
            services.AddHttpClient(CustomerAuthenticationDefaults.OidcBackchannel, Client => Client.Timeout = TimeSpan.FromSeconds(30))
                .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
                .AddHttpMessageHandler<CustomerIssuerBackchannelHandler>();
            services.AddScoped(Provider => new CustomerApiClient(
                Provider.GetRequiredService<IHttpClientFactory>().CreateClient(CustomerAuthenticationDefaults.Backchannel),
                Options, Provider.GetRequiredService<ICustomerTokenProvider>()));
            services.AddAuthentication(Authentication =>
            {
                Authentication.DefaultAuthenticateScheme ??= CustomerAuthenticationDefaults.CookieScheme;
                Authentication.DefaultSignInScheme ??= CustomerAuthenticationDefaults.CookieScheme;
                Authentication.DefaultChallengeScheme ??= CustomerAuthenticationDefaults.OidcScheme;
            })
                .AddCookie(CustomerAuthenticationDefaults.CookieScheme, Cookie =>
                {
                    Cookie.Cookie.Name = "Customer.Authentication";
                    Cookie.Cookie.HttpOnly = true;
                    Cookie.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                    Cookie.Cookie.SameSite = SameSiteMode.Lax;
                    Cookie.SlidingExpiration = false;
                    Cookie.ExpireTimeSpan = TimeSpan.FromHours(24);
                    Cookie.Events.OnRedirectToLogin = Context =>
                    {
                        Context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        return Task.CompletedTask;
                    };
                })
                .AddOpenIdConnect(CustomerAuthenticationDefaults.OidcScheme, Oidc =>
                {
                    Oidc.SignInScheme = CustomerAuthenticationDefaults.CookieScheme;
                    Oidc.Authority = Options.GetAuthority().AbsoluteUri;
                    Oidc.ClientId = Options.ClientId;
                    Oidc.ResponseType = OpenIdConnectResponseType.Code;
                    Oidc.ResponseMode = OpenIdConnectResponseMode.Query;
                    Oidc.CallbackPath = CustomerAuthenticationDefaults.RoutePrefix + "/callback";
                    Oidc.UsePkce = true;
                    Oidc.SaveTokens = true;
                    Oidc.MapInboundClaims = false;
                    Oidc.GetClaimsFromUserInfoEndpoint = false;
                    Oidc.RequireHttpsMetadata = true;
                    Oidc.TokenValidationParameters.ValidIssuer = Options.GetAuthority().AbsoluteUri;
                    Oidc.TokenValidationParameters.NameClaimType = "name";
                    Oidc.TokenValidationParameters.ClockSkew = TimeSpan.FromSeconds(30);
                    Oidc.Scope.Clear();
                    foreach (string Scope in Options.GetScopes())
                    {
                        Oidc.Scope.Add(Scope);
                    }
                    Oidc.Events.OnRedirectToIdentityProvider = async Context =>
                    {
                        OpenIdConnectConfiguration Configuration = await Context.Options.ConfigurationManager!
                            .GetConfigurationAsync(Context.HttpContext.RequestAborted);
                        CustomerIssuerBackchannelHandler.ValidateConfiguration(Configuration, Options.GetAuthority());
                        CustomerIssuerBackchannelHandler.ValidateEndpoint(Context.ProtocolMessage.IssuerAddress, Options.GetAuthority());
                        Context.ProtocolMessage.SetParameter("resource", Options.Resource);
                        if (Options.AdditionalResources.Count > 0)
                        {
                            // OIDC middleware uses scalar parameters; append the RFC 8707 repeated values to its endpoint.
                            Context.ProtocolMessage.IssuerAddress += (Context.ProtocolMessage.IssuerAddress.Contains('?') ? "&" : "?")
                                + string.Join("&", Options.AdditionalResources.Select(Item => "resource=" + Uri.EscapeDataString(Item.Resource)));
                        }
                    };
                    Oidc.Events.OnAuthorizationCodeReceived = async Context =>
                    {
                        Context.TokenEndpointRequest!.SetParameter("resource", Options.Resource);
                        OpenIdConnectConfiguration Configuration = await Context.Options.ConfigurationManager!
                            .GetConfigurationAsync(Context.HttpContext.RequestAborted);
                        CustomerIssuerBackchannelHandler.ValidateConfiguration(Configuration, Options.GetAuthority());
                    };
                    Oidc.Events.OnTokenValidated = Context =>
                    {
                        string? ReturnedScopes = Context.TokenEndpointResponse?.Scope;
                        if (ReturnedScopes is not null
                            && ReturnedScopes.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                                .Except(Options.GetResourceScopes(Options.Resource), StringComparer.Ordinal).Any())
                        {
                            Context.Fail("The initial token scopes exceed the selected resource.");
                            return Task.CompletedTask;
                        }
                        if (Options.AdditionalResources.Count > 0 && string.IsNullOrEmpty(Context.TokenEndpointResponse?.RefreshToken))
                        {
                            Context.Fail("Combined connections require an approved refresh credential.");
                            return Task.CompletedTask;
                        }
                        Context.Properties!.Items["customer.initial_scope"] = ReturnedScopes
                            ?? string.Join(" ", Options.GetResourceScopes(Options.Resource));
                        Context.Properties!.Items["customer.nonce"] = Context.Principal!.FindFirst("nonce")?.Value;
                        string? Expiry = Context.TokenEndpointResponse?.GetParameter("connection_expires_at");
                        if (long.TryParse(Expiry, NumberStyles.None, CultureInfo.InvariantCulture, out long Unix))
                        {
                            Context.Properties!.Items["customer.connection_expiry"] = Unix.ToString(CultureInfo.InvariantCulture);
                        }
                        return Task.CompletedTask;
                    };
                    Oidc.Events.OnTicketReceived = Context =>
                    {
                        string InitialScopes = Context.Properties!.Items["customer.initial_scope"]!;
                        List<AuthenticationToken> Tokens = Context.Properties.GetTokens().Where(Token => Token.Name != "scope").ToList();
                        Tokens.Add(new AuthenticationToken { Name = "scope", Value = InitialScopes });
                        Context.Properties.StoreTokens(Tokens);
                        Context.Properties.Items.Remove("customer.initial_scope");
                        ClaimsIdentity Identity = (ClaimsIdentity)Context.Principal!.Identity!;
                        Identity.AddClaim(new Claim(CustomerAuthenticationDefaults.SessionClaim, Convert.ToHexString(RandomNumberGenerator.GetBytes(32))));
                        DateTimeOffset Expiry = DateTimeOffset.UtcNow.AddHours(24);
                        if (Context.Properties!.Items.TryGetValue("customer.connection_expiry", out string? Value)
                            && long.TryParse(Value, out long Unix))
                        {
                            DateTimeOffset ProviderExpiry = DateTimeOffset.FromUnixTimeSeconds(Unix);
                            if (ProviderExpiry < Expiry)
                            {
                                Expiry = ProviderExpiry;
                            }
                        }
                        else if (string.IsNullOrEmpty(Context.Properties.GetTokenValue("refresh_token")))
                        {
                            Expiry = DateTimeOffset.Parse(Context.Properties.GetTokenValue("expires_at")!, CultureInfo.InvariantCulture);
                        }
                        Context.Properties.ExpiresUtc = Expiry;
                        Context.Properties.AllowRefresh = false;
                        return Task.CompletedTask;
                    };
                    Oidc.Events.OnRemoteFailure = Context =>
                    {
                        Context.HandleResponse();
                        Context.Response.Redirect(Context.Request.PathBase + CustomerAuthenticationDefaults.RoutePrefix + "?error=signin_failed");
                        return Task.CompletedTask;
                    };
                });
            services.AddOptions<CookieAuthenticationOptions>(CustomerAuthenticationDefaults.CookieScheme)
                .Configure<ICustomerSessionStore>((Cookie, Store) => Cookie.SessionStore = Store);
            services.AddOptions<OpenIdConnectOptions>(CustomerAuthenticationDefaults.OidcScheme)
                .Configure<IHttpClientFactory>((Oidc, Clients) => Oidc.Backchannel = Clients.CreateClient(CustomerAuthenticationDefaults.OidcBackchannel));
            return services;
        }

        public static IEndpointRouteBuilder MapCustomerAuthentication(this IEndpointRouteBuilder endpoints)
        {
            RouteGroupBuilder Group = endpoints.MapGroup(CustomerAuthenticationDefaults.RoutePrefix);
            Group.WithMetadata(new CustomerAuthenticationEndpoint());
            Group.AddEndpointFilter(async (Context, Next) =>
            {
                Context.HttpContext.Response.Headers.CacheControl = "no-store";
                Context.HttpContext.Response.Headers["Referrer-Policy"] = "no-referrer";
                try
                {
                    return await Next(Context);
                }
                catch (CustomerAuthenticationException Failure)
                {
                    return Results.Json(new { code = Failure.Code }, statusCode: Failure.Code == "revocation_failed" ? 502 : 401);
                }
                catch (HttpRequestException Failure)
                {
                    return Results.Json(new { code = "api_unavailable" }, statusCode: (int?)Failure.StatusCode ?? 502);
                }
            });
            Group.MapGet("", RenderAccountAsync).AllowAnonymous();
            Group.MapGet("/login", (HttpContext Context) =>
            {
                string Destination = Context.Request.PathBase + CustomerAuthenticationDefaults.RoutePrefix;
                return Results.Challenge(new AuthenticationProperties { RedirectUri = Destination },
                    new[] { CustomerAuthenticationDefaults.OidcScheme });
            }).AllowAnonymous();
            Group.MapGet("/session", async (HttpContext Context, CustomerServerConnection Connection) =>
            {
                AuthenticateResult Result = await Context.AuthenticateAsync(CustomerAuthenticationDefaults.CookieScheme);
                if (!Result.Succeeded)
                {
                    return Results.Ok(new { authenticated = false });
                }
                return Results.Ok(new
                {
                    authenticated = true,
                    name = Result.Principal!.Identity?.Name,
                    subject = Result.Principal.FindFirst("sub")?.Value,
                    expiresUtc = Result.Properties!.ExpiresUtc,
                    organizationId = await Connection.GetSelectedOrganizationAsync()
                });
            });
            Group.MapGet("/organizations", async (CustomerApiClient Api, CancellationToken Cancellation) =>
                Results.Ok(await Api.GetOrganizationsAsync(cancellationToken: Cancellation)))
                .RequireAuthorization(new Microsoft.AspNetCore.Authorization.AuthorizeAttribute { AuthenticationSchemes = CustomerAuthenticationDefaults.CookieScheme });
            Group.MapPost("/organization", async (HttpContext Context, IAntiforgery Antiforgery, CustomerServerConnection Connection, CustomerApiClient Api) =>
            {
                if (!await Antiforgery.IsRequestValidAsync(Context))
                {
                    return Results.BadRequest(new { code = "invalid_antiforgery" });
                }
                IFormCollection Form = await Context.Request.ReadFormAsync(Context.RequestAborted);
                if (!Guid.TryParse(Form["organizationId"], out Guid Id) || Id == Guid.Empty)
                {
                    return Results.BadRequest(new { code = "invalid_organization" });
                }
                await Connection.SelectOrganizationAsync(Id, Api, Context.RequestAborted);
                return Results.LocalRedirect(Context.Request.PathBase + CustomerAuthenticationDefaults.RoutePrefix);
            }).RequireAuthorization(new Microsoft.AspNetCore.Authorization.AuthorizeAttribute { AuthenticationSchemes = CustomerAuthenticationDefaults.CookieScheme });
            foreach (string Action in new[] { "logout", "disconnect" })
            {
                bool Revoke = Action == "disconnect";
                Group.MapPost("/" + Action, async (HttpContext Context, IAntiforgery Antiforgery, CustomerServerConnection Connection) =>
                {
                    if (!await Antiforgery.IsRequestValidAsync(Context))
                    {
                        return Results.BadRequest(new { code = "invalid_antiforgery" });
                    }
                    if (Revoke)
                    {
                        await Connection.DisconnectAsync(Context.RequestAborted);
                    }
                    else
                    {
                        await Connection.SignOutAsync(Context.RequestAborted);
                    }
                    await Context.SignOutAsync(CustomerAuthenticationDefaults.CookieScheme);
                    return Results.LocalRedirect(Context.Request.PathBase + CustomerAuthenticationDefaults.RoutePrefix);
                }).RequireAuthorization(new Microsoft.AspNetCore.Authorization.AuthorizeAttribute { AuthenticationSchemes = CustomerAuthenticationDefaults.CookieScheme });
            }
            return endpoints;
        }

        private static async Task<IResult> RenderAccountAsync(HttpContext context, IAntiforgery antiforgery, CustomerApiClient api)
        {
            string Root = context.Request.PathBase + CustomerAuthenticationDefaults.RoutePrefix;
            AuthenticateResult Session = await context.AuthenticateAsync(CustomerAuthenticationDefaults.CookieScheme);
            StringBuilder Html = new StringBuilder("<!doctype html><html lang=\"en\"><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>Customer connection</title><main><h1>Customer connection</h1>");
            if (context.Request.Query.ContainsKey("error"))
            {
                Html.Append("<p role=\"alert\">Sign-in was cancelled or could not be completed. Please try again.</p>");
            }
            if (!Session.Succeeded)
            {
                Html.Append("<p>Connect your MCS or XTR account to this application.</p><a href=\"")
                    .Append(WebUtility.HtmlEncode(Root + "/login")).Append("\">Sign in</a>");
            }
            else
            {
                Html.Append("<p>Connected as ").Append(WebUtility.HtmlEncode(Session.Principal!.Identity?.Name ?? "customer"))
                    .Append(".</p><p>Connection ends at ").Append(WebUtility.HtmlEncode(Session.Properties!.ExpiresUtc?.ToString("u"))).Append(".</p>");
                AntiforgeryTokenSet Tokens = antiforgery.GetAndStoreTokens(context);
                string Hidden = "<input type=\"hidden\" name=\"" + WebUtility.HtmlEncode(Tokens.FormFieldName)
                    + "\" value=\"" + WebUtility.HtmlEncode(Tokens.RequestToken) + "\">";
                try
                {
                    CustomerPage<CustomerOrganization> Organizations = await api.GetOrganizationsAsync(cancellationToken: context.RequestAborted);
                    Html.Append("<form method=\"post\" action=\"").Append(WebUtility.HtmlEncode(Root + "/organization")).Append("\">").Append(Hidden)
                        .Append("<label>Organization <select name=\"organizationId\">");
                    Session.Properties.Items.TryGetValue("customer.organization", out string? Selected);
                    foreach (CustomerOrganization Organization in Organizations.Items)
                    {
                        Html.Append("<option value=\"").Append(Organization.OrganizationId).Append('"');
                        if (Organization.OrganizationId.ToString("D") == Selected)
                        {
                            Html.Append(" selected");
                        }
                        Html.Append('>').Append(WebUtility.HtmlEncode(Organization.OrganizationName)).Append("</option>");
                    }
                    Html.Append("</select></label><button type=\"submit\">Select organization</button></form>");
                }
                catch (Exception Failure) when (Failure is CustomerAuthenticationException or HttpRequestException)
                {
                    Html.Append("<p role=\"alert\">Organizations are unavailable. Reconnect if this connection has expired.</p><a href=\"")
                        .Append(WebUtility.HtmlEncode(Root + "/login")).Append("\">Reconnect</a>");
                }
                foreach (string Action in new[] { "logout", "disconnect" })
                {
                    Html.Append("<form method=\"post\" action=\"").Append(WebUtility.HtmlEncode(Root + "/" + Action)).Append("\">")
                        .Append(Hidden).Append("<button type=\"submit\">").Append(Action == "logout" ? "Sign out locally" : "Revoke and disconnect").Append("</button></form>");
                }
            }
            Html.Append("</main></html>");
            return Results.Content(Html.ToString(), "text/html; charset=utf-8");
        }
    }
}
