using System.Net.Http.Headers;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;

namespace XTR.Identity
{
    /// <summary>Organization-scoped requests from a trusted process using a managed workload key.</summary>
    [UnsupportedOSPlatform("browser")]
    public sealed class WorkloadApiClient
    {
        private readonly HttpClient Http;
        private readonly Uri BaseAddress;
        private readonly AuthenticationHeaderValue Authorization;

        /// <summary>Use the provider's Authentication API or an explicitly approved HTTPS API base.</summary>
        public WorkloadApiClient(IdentityProvider provider, string apiKey, Uri? apiBaseAddress = null)
            : this(provider, apiKey, apiBaseAddress, null)
        {
        }

        internal WorkloadApiClient(IdentityProvider provider, string apiKey, Uri? apiBaseAddress, HttpClient? httpClient)
        {
            if (OperatingSystem.IsBrowser())
            {
                throw new PlatformNotSupportedException("Workload keys require a trusted process.");
            }
            if (provider is not (IdentityProvider.MCS or IdentityProvider.XTR))
            {
                throw new ArgumentException("Select MCS or XTR.", nameof(provider));
            }
            if (apiKey is null || !Regex.IsMatch(apiKey, @"\Axtr_wk_[A-Za-z0-9_-]{22}\.[A-Za-z0-9_-]{43}\z"))
            {
                throw new ArgumentException("Supply a managed workload API key.", nameof(apiKey));
            }

            BaseAddress = apiBaseAddress ?? new XtrIdentityOptions { Provider = provider }.GetApiBaseAddress();
            XtrIdentityOptions.ValidateAddress(BaseAddress, nameof(apiBaseAddress));
            if (!BaseAddress.AbsoluteUri.EndsWith("/", StringComparison.Ordinal))
            {
                throw new ArgumentException("The API base address must end in a slash.", nameof(apiBaseAddress));
            }

            Authorization = new AuthenticationHeaderValue("XTR-Workload", apiKey);
            Http = httpClient ?? Transport.Client;
        }

        /// <summary>Send once to a relative API path with an explicit target organization.</summary>
        public async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            if (organizationId == Guid.Empty)
            {
                throw new ArgumentException("A nonempty organization ID is required.", nameof(organizationId));
            }
            if (request.Headers.Contains("Authorization")
                || request.Headers.Contains("MCS-Organization-Id")
                || request.Headers.Contains("Host"))
            {
                throw new ArgumentException("The SDK manages authentication, organization and host headers.", nameof(request));
            }

            request.RequestUri = ResolveDestination(request.RequestUri);
            request.Headers.Add("MCS-Organization-Id", organizationId.ToString("D"));
            request.Headers.Authorization = Authorization;
            try
            {
                return await IdentityApiClient.SendWithoutRedirectsAsync(Http, request, cancellationToken);
            }
            finally
            {
                // The caller and response can retain the request after the send completes.
                request.Headers.Authorization = null;
            }
        }

        private Uri ResolveDestination(Uri? path)
        {
            if (path is null || path.IsAbsoluteUri)
            {
                throw new ArgumentException("Supply a relative API path.", nameof(path));
            }

            string Relative = path.OriginalString;
            string DecodedPath = Uri.UnescapeDataString(Relative.Split('?', 2)[0]);
            if (Relative.Contains('#') || DecodedPath.StartsWith('/') || DecodedPath.Contains('\\')
                || DecodedPath.Split('/').Any(Part => Part is "." or ".."))
            {
                throw new ArgumentException("Supply a relative API path.", nameof(path));
            }

            Uri Destination = new Uri(BaseAddress, path);
            if (!BaseAddress.IsBaseOf(Destination) || !string.IsNullOrEmpty(Destination.UserInfo)
                || !Destination.AbsoluteUri.StartsWith(BaseAddress.AbsoluteUri, StringComparison.Ordinal))
            {
                throw new ArgumentException("The destination is outside the configured API base.");
            }
            return Destination;
        }

        private static class Transport
        {
            internal static readonly HttpClient Client = new HttpClient(new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5)
            })
            {
                Timeout = TimeSpan.FromSeconds(30)
            };
        }
    }
}
