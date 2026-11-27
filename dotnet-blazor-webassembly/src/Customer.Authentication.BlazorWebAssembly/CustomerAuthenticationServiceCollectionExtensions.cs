using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Customer.Authentication.BlazorWebAssembly
{
    public static class CustomerAuthenticationServiceCollectionExtensions
    {
        public static IServiceCollection AddCustomerWebAssemblyAuthentication(
            this IServiceCollection services,
            Action<CustomerAuthenticationOptions> configure)
        {
            ArgumentNullException.ThrowIfNull(configure);
            if (services.Any(Service => Service.ServiceType == typeof(CustomerBrowserSession)))
            {
                throw new InvalidOperationException("Register exactly one MCS or XTR browser connection at startup.");
            }
            CustomerAuthenticationOptions Options = new CustomerAuthenticationOptions();
            configure(Options);
            Options.Validate();
            if (!Options.Scopes.Contains("offline_access", StringComparer.Ordinal))
            {
                throw new ArgumentException("The browser SDK requires the approved offline_access scope for rotating refresh sessions.");
            }
            services.AddSingleton(Options);
            services.AddScoped<CustomerBrowserSession>();
            services.AddRemoteAuthentication<RemoteAuthenticationState, RemoteUserAccount, CustomerBrowserOptions>();
            services.AddOptions<RemoteAuthenticationOptions<CustomerBrowserOptions>>()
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
                    Remote.UserOptions.AuthenticationType = "CustomerOidc";
                });
            services.AddCascadingAuthenticationState();
            services.AddScoped<CustomerRemoteAuthenticationService>();
            services.Replace(ServiceDescriptor.Scoped<AuthenticationStateProvider>(Provider =>
                Provider.GetRequiredService<CustomerRemoteAuthenticationService>()));
            services.Replace(ServiceDescriptor.Scoped<IAccessTokenProvider>(Provider =>
                Provider.GetRequiredService<CustomerRemoteAuthenticationService>()));
            services.Replace(ServiceDescriptor.Scoped<IRemoteAuthenticationService<RemoteAuthenticationState>>(Provider =>
                Provider.GetRequiredService<CustomerRemoteAuthenticationService>()));
            services.AddScoped<ICustomerTokenProvider>(Provider => Provider.GetRequiredService<CustomerRemoteAuthenticationService>());
            services.AddScoped<CustomerBrowserHttpClient>();
            services.AddScoped<CustomerApiClient>(Provider => new CustomerApiClient(
                Provider.GetRequiredService<CustomerBrowserHttpClient>(), Options, Provider.GetRequiredService<ICustomerTokenProvider>()));
            return services;
        }
    }
}
