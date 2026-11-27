using Microsoft.JSInterop;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;

namespace Customer.Authentication.BlazorWebAssembly
{
    public sealed class CustomerBrowserSession : IAsyncDisposable
    {
        private readonly IJSRuntime JavaScript;
        private readonly IOptionsSnapshot<RemoteAuthenticationOptions<CustomerBrowserOptions>> Options;
        private Task<IJSObjectReference>? ModuleTask;

        public CustomerBrowserSession(
            IJSRuntime javaScript,
            IOptionsSnapshot<RemoteAuthenticationOptions<CustomerBrowserOptions>> options)
        {
            JavaScript = javaScript;
            Options = options;
        }

        public Guid? OrganizationId { get; private set; }

        public event Action? Changed;
        public event Action? AuthenticationChanged;

        internal async Task EnsureInitializedAsync()
        {
            IJSObjectReference Module = await GetModuleAsync();
            await Module.InvokeVoidAsync("install");
            await JavaScript.InvokeVoidAsync("AuthenticationService.init", Options.Value.ProviderOptions);
        }

        internal async Task<string> GetAccessTokenAsync(string resource, CancellationToken cancellationToken)
        {
            CustomerBrowserOptions Configuration = Options.Value.ProviderOptions;
            if (resource != Configuration.Resource && !Configuration.Resources.Contains(resource, StringComparer.Ordinal))
            {
                throw new ArgumentException("The API resource was not configured at startup.", nameof(resource));
            }
            await EnsureInitializedAsync();
            IJSObjectReference Module = await GetModuleAsync();
            try
            {
                return await Module.InvokeAsync<string>("getResourceAccessToken", cancellationToken, resource);
            }
            catch (JSException Failure) when (Failure.Message.Contains("resource_denied:", StringComparison.Ordinal))
            {
                throw new CustomerAuthenticationException("resource_denied", "Access to the requested API is unavailable.", Failure);
            }
            catch (JSException Failure)
            {
                SelectOrganization(null);
                AuthenticationChanged?.Invoke();
                throw new CustomerAuthenticationException("reconnect_required", "Sign in to establish a new connection.", Failure);
            }
        }

        public void SelectOrganization(Guid? organizationId)
        {
            if (organizationId == Guid.Empty)
            {
                throw new ArgumentException("Select a nonempty organization identifier.", nameof(organizationId));
            }

            OrganizationId = organizationId;
            Changed?.Invoke();
        }

        public async Task DisconnectAsync(CancellationToken cancellationToken = default)
        {
            await EnsureInitializedAsync();
            IJSObjectReference Module = await GetModuleAsync();
            await Module.InvokeVoidAsync("disconnect", cancellationToken);
            SelectOrganization(null);
            AuthenticationChanged?.Invoke();
        }

        public async Task SignOutAsync(CancellationToken cancellationToken = default)
        {
            IJSObjectReference Module = await GetModuleAsync();
            await Module.InvokeVoidAsync("signOut", cancellationToken, Options.Value.ProviderOptions);
            SelectOrganization(null);
            AuthenticationChanged?.Invoke();
        }

        private Task<IJSObjectReference> GetModuleAsync()
        {
            ModuleTask ??= JavaScript.InvokeAsync<IJSObjectReference>(
                "import", "./_content/Customer.Authentication.BlazorWebAssembly/customer-authentication.js").AsTask();
            return ModuleTask;
        }

        public async ValueTask DisposeAsync()
        {
            if (ModuleTask is not null)
            {
                IJSObjectReference Module = await ModuleTask;
                await Module.DisposeAsync();
            }
        }
    }
}
