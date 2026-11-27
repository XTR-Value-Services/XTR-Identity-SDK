using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;

namespace Customer.Authentication.BlazorWebAssembly
{
    public sealed class CustomerRemoteAuthenticationService
        : RemoteAuthenticationService<RemoteAuthenticationState, RemoteUserAccount, CustomerBrowserOptions>, ICustomerResourceTokenProvider, IDisposable
    {
        private readonly CustomerBrowserSession Session;
        private bool IsAuthenticated;

        public CustomerRemoteAuthenticationService(
            IJSRuntime jsRuntime,
            IOptionsSnapshot<RemoteAuthenticationOptions<CustomerBrowserOptions>> options,
            NavigationManager navigation,
            AccountClaimsPrincipalFactory<RemoteUserAccount> accountClaimsPrincipalFactory,
            ILogger<RemoteAuthenticationService<RemoteAuthenticationState, RemoteUserAccount, CustomerBrowserOptions>> logger,
            CustomerBrowserSession session)
            : base(jsRuntime, options, navigation, accountClaimsPrincipalFactory, logger)
        {
            Session = session;
            Session.AuthenticationChanged += OnSessionChanged;
        }

        private void OnSessionChanged()
        {
            // Reporting an already anonymous connection must not replace the caller's page.
            if (IsAuthenticated)
            {
                NotifyAuthenticationStateChanged(ReadAuthenticationStateAsync());
            }
        }

        private async Task<AuthenticationState> ReadAuthenticationStateAsync()
        {
            return new AuthenticationState(await GetAuthenticatedUser());
        }

        public override Task<AuthenticationState> GetAuthenticationStateAsync()
        {
            return ReadAuthenticationStateAsync();
        }

        public void Dispose()
        {
            Session.AuthenticationChanged -= OnSessionChanged;
        }

        protected override async ValueTask<ClaimsPrincipal> GetAuthenticatedUser()
        {
            try
            {
                await Session.EnsureInitializedAsync();
                ClaimsPrincipal Principal = await base.GetAuthenticatedUser();
                IsAuthenticated = Principal.Identity?.IsAuthenticated == true;
                return Principal;
            }
            catch (JSException)
            {
                IsAuthenticated = false;
                return new ClaimsPrincipal(new ClaimsIdentity());
            }
        }

        public override async Task<RemoteAuthenticationResult<RemoteAuthenticationState>> SignInAsync(
            RemoteAuthenticationContext<RemoteAuthenticationState> context)
        {
            try
            {
                await Session.EnsureInitializedAsync();
                return await base.SignInAsync(context);
            }
            catch (JSException)
            {
                return new RemoteAuthenticationResult<RemoteAuthenticationState>
                {
                    Status = RemoteAuthenticationStatus.Failure,
                    ErrorMessage = "The authentication provider could not be reached or verified. Please try connecting again."
                };
            }
        }

        public override async Task<RemoteAuthenticationResult<RemoteAuthenticationState>> CompleteSignInAsync(
            RemoteAuthenticationContext<RemoteAuthenticationState> context)
        {
            await Session.EnsureInitializedAsync();
            return await base.CompleteSignInAsync(context);
        }

        public override async Task<RemoteAuthenticationResult<RemoteAuthenticationState>> SignOutAsync(
            RemoteAuthenticationContext<RemoteAuthenticationState> context)
        {
            await Session.EnsureInitializedAsync();
            RemoteAuthenticationResult<RemoteAuthenticationState> Result = await base.SignOutAsync(context);
            Session.SelectOrganization(null);
            return Result;
        }

        public override async Task<RemoteAuthenticationResult<RemoteAuthenticationState>> CompleteSignOutAsync(
            RemoteAuthenticationContext<RemoteAuthenticationState> context)
        {
            await Session.EnsureInitializedAsync();
            return await base.CompleteSignOutAsync(context);
        }

        public override async ValueTask<AccessTokenResult> RequestAccessToken()
        {
            await Session.EnsureInitializedAsync();
            AccessTokenResult Result = await base.RequestAccessToken();
            NotifySessionIfExpired(Result);
            return Result;
        }

        public override async ValueTask<AccessTokenResult> RequestAccessToken(AccessTokenRequestOptions options)
        {
            await Session.EnsureInitializedAsync();
            AccessTokenResult Result = await base.RequestAccessToken(options);
            NotifySessionIfExpired(Result);
            return Result;
        }

        public async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AccessTokenResult Result = await RequestAccessToken();
            cancellationToken.ThrowIfCancellationRequested();
            if (!Result.TryGetToken(out AccessToken? Token))
            {
                throw new AccessTokenNotAvailableException(Navigation, Result, Array.Empty<string>());
            }

            return Token.Value;
        }

        public Task<string> GetAccessTokenAsync(string resource, CancellationToken cancellationToken = default)
        {
            return Session.GetAccessTokenAsync(resource, cancellationToken);
        }

        private void NotifySessionIfExpired(AccessTokenResult result)
        {
            if (result.Status == AccessTokenResultStatus.RequiresRedirect)
            {
                Session.SelectOrganization(null);
                if (IsAuthenticated)
                {
                    IsAuthenticated = false;
                    NotifyAuthenticationStateChanged(Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity()))));
                }
            }
        }
    }
}
