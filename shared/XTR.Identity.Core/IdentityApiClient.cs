using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;

namespace XTR.Identity
{
    public sealed class IdentityApiClient
    {
        private readonly HttpClient Http;
        private readonly IIdentityTokenProvider Tokens;
        private readonly Uri BaseAddress;
        private readonly string Resource;
        private readonly XtrIdentityOptions Options;

        /// <summary>The supplied transport must disable automatic redirects. Platform registrations do this by default.</summary>
        public IdentityApiClient(HttpClient httpClient, XtrIdentityOptions options, IIdentityTokenProvider tokens)
            : this(httpClient, options, tokens, options.Resource)
        {
        }

        public IdentityApiClient(HttpClient httpClient, XtrIdentityOptions options, IIdentityTokenProvider tokens, string resource)
        {
            options.Validate();
            if (resource != options.Resource && tokens is not IIdentityResourceTokenProvider)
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
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Tokens is IIdentityResourceTokenProvider Resources
                ? await Resources.GetAccessTokenAsync(Resource, cancellationToken)
                : await Tokens.GetAccessTokenAsync(cancellationToken));
            request.Headers.Remove("MCS-Organization-Id");
            if (organizationId.HasValue)
            {
                request.Headers.Add("MCS-Organization-Id", organizationId.Value.ToString("D"));
            }
            return await SendWithoutRedirectsAsync(Http, request, cancellationToken);
        }

        internal static async Task<HttpResponseMessage> SendWithoutRedirectsAsync(
            HttpClient http,
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            HttpResponseMessage Response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if ((int)Response.StatusCode is >= 300 and < 400)
            {
                Response.Dispose();
                throw new XtrIdentityException("redirect_rejected", "Authenticated API redirects are not followed.");
            }
            return Response;
        }

        public Task<IdentityProfile> GetMeAsync(CancellationToken cancellationToken = default)
        {
            return ReadAsync<IdentityProfile>("Me", null, cancellationToken);
        }

        public Task<IdentityPage<IdentityOrganization>> GetOrganizationsAsync(string? cursor = null, CancellationToken cancellationToken = default)
        {
            return ReadAsync<IdentityPage<IdentityOrganization>>("Organizations" + CursorQuery(cursor), null, cancellationToken);
        }

        public Task<IdentityOrganization> GetOrganizationAsync(Guid organizationId, CancellationToken cancellationToken = default)
        {
            return ReadAsync<IdentityOrganization>("Organization", organizationId, cancellationToken);
        }

        public Task<IdentityAccess> GetAccessAsync(Guid organizationId, CancellationToken cancellationToken = default)
        {
            return ReadAsync<IdentityAccess>("Access", organizationId, cancellationToken);
        }

        public Task<IdentityPage<IdentityApplication>> GetApplicationsAsync(Guid organizationId, string? cursor = null, CancellationToken cancellationToken = default)
        {
            return ReadAsync<IdentityPage<IdentityApplication>>("Applications" + CursorQuery(cursor), organizationId, cancellationToken);
        }

        public Task<IdentityPage<IdentityEntitlement>> GetEntitlementsAsync(Guid organizationId, string? cursor = null, CancellationToken cancellationToken = default)
        {
            return ReadAsync<IdentityPage<IdentityEntitlement>>("Entitlements" + CursorQuery(cursor), organizationId, cancellationToken);
        }

        public Task<IdentityPage<IdentityUser>> GetUsersAsync(Guid organizationId, int offset = 0, int limit = 50, CancellationToken cancellationToken = default)
        {
            return ReadAsync<IdentityPage<IdentityUser>>("Users" + PageQuery(offset, limit), organizationId, cancellationToken);
        }

        public Task<IdentityPage<IdentityGroup>> GetGroupsAsync(Guid organizationId, int offset = 0, int limit = 50, CancellationToken cancellationToken = default)
        {
            return ReadAsync<IdentityPage<IdentityGroup>>("Groups" + PageQuery(offset, limit), organizationId, cancellationToken);
        }

        public async IAsyncEnumerable<IdentityUser> EnumerateUsersAsync(
            Guid organizationId,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            int Offset = 0;
            while (true)
            {
                IdentityPage<IdentityUser> Page = await GetUsersAsync(organizationId, Offset, cancellationToken: cancellationToken);
                foreach (IdentityUser User in Page.Items)
                {
                    yield return User;
                }
                if (Page.NextOffset is null)
                {
                    yield break;
                }
                if (Page.NextOffset <= Offset)
                {
                    throw new XtrIdentityException("invalid_page", "The API returned a nonadvancing page.");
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
                IdentityApiClient Authentication = new IdentityApiClient(Http, Options, Tokens, "urn:xtr:authentication-api");
                return await Authentication.ReadAsync<T>(path, organizationId, cancellationToken);
            }
            using HttpRequestMessage Request = new HttpRequestMessage(HttpMethod.Get, "api/Integrations/v1/" + path);
            using HttpResponseMessage Response = await SendAsync(Request, organizationId, cancellationToken);
            if (!Response.IsSuccessStatusCode)
            {
                throw new HttpRequestException("The Authentication API rejected the request.", null, Response.StatusCode);
            }
            return await Response.Content.ReadFromJsonAsync<T>(cancellationToken)
                ?? throw new XtrIdentityException("invalid_response", "The API returned an empty response.");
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
