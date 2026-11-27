using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace XTR.Identity.BlazorWebAssembly
{
    public static class XtrIdentityServiceCollectionExtensions
    {
        public static IServiceCollection AddXtrIdentity(
            this IServiceCollection services,
            Action<XtrIdentityOptions> configure)
        {
            ArgumentNullException.ThrowIfNull(configure);
            if (services.Any(Service => Service.ServiceType == typeof(IdentityBrowserSession)))
            {
                throw new InvalidOperationException("Register exactly one MCS or XTR browser connection at startup.");
            }
            XtrIdentityOptions Options = new XtrIdentityOptions();
            configure(Options);
            Options.Validate();
            if (!Options.Scopes.Contains("offline_access", StringComparer.Ordinal))
            {
                throw new ArgumentException("The browser SDK requires the approved offline_access scope for rotating refresh sessions.");
            }
            services.AddSingleton(Options);
            services.AddScoped<IdentityBrowserSession>();
            services.AddRemoteAuthentication<RemoteAuthenticationState, RemoteUserAccount, IdentityBrowserOptions>();
            services.AddOptions<RemoteAuthenticationOptions<IdentityBrowserOptions>>()
                .Configure<NavigationManager>((Remote, Navigation) =>
                {
                    Remote.ProviderOptions.Authority = Options.GetAuthority().AbsoluteUri;
                    Remote.ProviderOptions.ClientId = Options.ClientId;
                    Remote.ProviderOptions.ResponseType = "code";
                    Remote.ProviderOptions.ResponseMode = "query";
                    Remote.ProviderOptions.RedirectUri = Navigation.ToAbsoluteUri("authentication/login-callback").AbsoluteUri;
                    Remote.ProviderOptions.PostLogoutRedirectUri = Navigation.ToAbsoluteUri("authentication/logout-callback").AbsoluteUri;
                    Remote.ProviderOptions.Resource = Options.Resource;
                    Remote.ProviderOptions.Resources = Options.GetResources();
                    Remote.ProviderOptions.ResourceScopes = Options.GetResources().ToDictionary(Resource => Resource, Options.GetResourceScopes);
                    Remote.ProviderOptions.RevocationEndpoint = new Uri(Options.GetAuthority(), "connect/revoke").AbsoluteUri;
                    Remote.ProviderOptions.DefaultScopes.Clear();
                    foreach (string Scope in Options.GetScopes())
                    {
                        Remote.ProviderOptions.DefaultScopes.Add(Scope);
                    }
                    Remote.ProviderOptions.AdditionalProviderParameters["resource"] = Options.Resource;
                    Remote.UserOptions.NameClaim = "name";
                    Remote.UserOptions.AuthenticationType = "IdentityOidc";
                });
            services.AddCascadingAuthenticationState();
            services.AddScoped<IdentityRemoteAuthenticationService>();
            services.Replace(ServiceDescriptor.Scoped<AuthenticationStateProvider>(Provider =>
                Provider.GetRequiredService<IdentityRemoteAuthenticationService>()));
            services.Replace(ServiceDescriptor.Scoped<IAccessTokenProvider>(Provider =>
                Provider.GetRequiredService<IdentityRemoteAuthenticationService>()));
            services.Replace(ServiceDescriptor.Scoped<IRemoteAuthenticationService<RemoteAuthenticationState>>(Provider =>
                Provider.GetRequiredService<IdentityRemoteAuthenticationService>()));
            services.AddScoped<IIdentityTokenProvider>(Provider => Provider.GetRequiredService<IdentityRemoteAuthenticationService>());
            services.AddScoped<IdentityBrowserHttpClient>();
            services.AddScoped<IdentityApiClient>(Provider => new IdentityApiClient(
                Provider.GetRequiredService<IdentityBrowserHttpClient>(), Options, Provider.GetRequiredService<IIdentityTokenProvider>()));
            return services;
        }
    }
}
