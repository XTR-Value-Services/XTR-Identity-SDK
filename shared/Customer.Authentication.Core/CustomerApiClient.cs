using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;

namespace Customer.Authentication
{
    public sealed class CustomerApiClient
    {
        private readonly HttpClient Http;
        private readonly ICustomerTokenProvider Tokens;
        private readonly Uri BaseAddress;
        private readonly string Resource;
        private readonly CustomerAuthenticationOptions Options;

        /// <summary>The supplied transport must disable automatic redirects. Platform registrations do this by default.</summary>
        public CustomerApiClient(HttpClient httpClient, CustomerAuthenticationOptions options, ICustomerTokenProvider tokens)
            : this(httpClient, options, tokens, options.Resource)
        {
        }

        public CustomerApiClient(HttpClient httpClient, CustomerAuthenticationOptions options, ICustomerTokenProvider tokens, string resource)
        {
            options.Validate();
            if (resource != options.Resource && tokens is not ICustomerResourceTokenProvider)
            {
                throw new ArgumentException("Additional resources require a resource-aware token provider.", nameof(tokens));
            }
            Http = httpClient;
            Tokens = tokens;
            BaseAddress = options.GetApiBaseAddress(resource);
            Resource = resource;
            Options = options;
        }

        public static HttpClient CreateHttpClient()
        {
            return new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
        }

        public async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            Guid? organizationId = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            Uri Destination = new Uri(BaseAddress, request.RequestUri ?? throw new ArgumentException("A request URI is required."));
            if (!BaseAddress.IsBaseOf(Destination) || !string.IsNullOrEmpty(Destination.UserInfo)
                || !string.IsNullOrEmpty(Destination.Fragment))
            {
                throw new ArgumentException("The destination is outside the configured API base.");
            }
            if (organizationId == Guid.Empty)
            {
                throw new ArgumentException("An organization ID cannot be empty.", nameof(organizationId));
            }
            request.RequestUri = Destination;
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Tokens is ICustomerResourceTokenProvider Resources
                ? await Resources.GetAccessTokenAsync(Resource, cancellationToken)
                : await Tokens.GetAccessTokenAsync(cancellationToken));
            request.Headers.Remove("MCS-Organization-Id");
            if (organizationId.HasValue)
            {
                request.Headers.Add("MCS-Organization-Id", organizationId.Value.ToString("D"));
            }
            HttpResponseMessage Response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if ((int)Response.StatusCode is >= 300 and < 400)
            {
                Response.Dispose();
                throw new CustomerAuthenticationException("redirect_rejected", "Authenticated API redirects are not followed.");
            }
            return Response;
        }

        public Task<CustomerProfile> GetMeAsync(CancellationToken cancellationToken = default)
        {
            return ReadAsync<CustomerProfile>("Me", null, cancellationToken);
        }

        public Task<CustomerPage<CustomerOrganization>> GetOrganizationsAsync(string? cursor = null, CancellationToken cancellationToken = default)
        {
            return ReadAsync<CustomerPage<CustomerOrganization>>("Organizations" + CursorQuery(cursor), null, cancellationToken);
        }

        public Task<CustomerOrganization> GetOrganizationAsync(Guid organizationId, CancellationToken cancellationToken = default)
        {
            return ReadAsync<CustomerOrganization>("Organization", organizationId, cancellationToken);
        }

        public Task<CustomerAccess> GetAccessAsync(Guid organizationId, CancellationToken cancellationToken = default)
        {
            return ReadAsync<CustomerAccess>("Access", organizationId, cancellationToken);
        }

        public Task<CustomerPage<CustomerApplication>> GetApplicationsAsync(Guid organizationId, string? cursor = null, CancellationToken cancellationToken = default)
        {
            return ReadAsync<CustomerPage<CustomerApplication>>("Applications" + CursorQuery(cursor), organizationId, cancellationToken);
        }

        public Task<CustomerPage<CustomerEntitlement>> GetEntitlementsAsync(Guid organizationId, string? cursor = null, CancellationToken cancellationToken = default)
        {
            return ReadAsync<CustomerPage<CustomerEntitlement>>("Entitlements" + CursorQuery(cursor), organizationId, cancellationToken);
        }

        public Task<CustomerPage<CustomerUser>> GetUsersAsync(Guid organizationId, int offset = 0, int limit = 50, CancellationToken cancellationToken = default)
        {
            return ReadAsync<CustomerPage<CustomerUser>>("Users" + PageQuery(offset, limit), organizationId, cancellationToken);
        }

        public Task<CustomerPage<CustomerGroup>> GetGroupsAsync(Guid organizationId, int offset = 0, int limit = 50, CancellationToken cancellationToken = default)
        {
            return ReadAsync<CustomerPage<CustomerGroup>>("Groups" + PageQuery(offset, limit), organizationId, cancellationToken);
        }

        public async IAsyncEnumerable<CustomerUser> EnumerateUsersAsync(
            Guid organizationId,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            int Offset = 0;
            while (true)
            {
                CustomerPage<CustomerUser> Page = await GetUsersAsync(organizationId, Offset, cancellationToken: cancellationToken);
                foreach (CustomerUser User in Page.Items)
                {
                    yield return User;
                }
                if (Page.NextOffset is null)
                {
                    yield break;
                }
                if (Page.NextOffset <= Offset)
                {
                    throw new CustomerAuthenticationException("invalid_page", "The API returned a nonadvancing page.");
                }
                Offset = Page.NextOffset.Value;
            }
        }

        private async Task<T> ReadAsync<T>(string path, Guid? organizationId, CancellationToken cancellationToken)
        {
            if (Resource != "urn:xtr:authentication-api")
            {
                if (!Options.GetResources().Contains("urn:xtr:authentication-api", StringComparer.Ordinal))
                {
                    throw new InvalidOperationException("Authentication API helpers require a configured authentication-api resource.");
                }
                // Identity helpers always use the explicitly configured Authentication API destination and token.
                CustomerApiClient Authentication = new CustomerApiClient(Http, Options, Tokens, "urn:xtr:authentication-api");
                return await Authentication.ReadAsync<T>(path, organizationId, cancellationToken);
            }
            using HttpRequestMessage Request = new HttpRequestMessage(HttpMethod.Get, "api/Integrations/v1/" + path);
            using HttpResponseMessage Response = await SendAsync(Request, organizationId, cancellationToken);
            if (!Response.IsSuccessStatusCode)
            {
                throw new HttpRequestException("The Authentication API rejected the request.", null, Response.StatusCode);
            }
            return await Response.Content.ReadFromJsonAsync<T>(cancellationToken)
                ?? throw new CustomerAuthenticationException("invalid_response", "The API returned an empty response.");
        }

        private static string CursorQuery(string? cursor)
        {
            return cursor is null ? string.Empty : "?cursor=" + Uri.EscapeDataString(cursor);
        }

        private static string PageQuery(int offset, int limit)
        {
            if (offset < 0 || limit is < 1 or > 100)
            {
                throw new ArgumentOutOfRangeException(nameof(offset), "Use offset >= 0 and limit between 1 and 100.");
            }
            return $"?offset={offset}&limit={limit}";
        }
    }
}
