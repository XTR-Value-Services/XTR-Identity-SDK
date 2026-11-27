using Microsoft.AspNetCore.Components.WebAssembly.Http;

namespace XTR.Identity.BlazorWebAssembly
{
    /// <summary>Browser API transport that rejects redirects and omits browser credentials.</summary>
    public sealed class IdentityBrowserHttpClient : HttpClient
    {
        public IdentityBrowserHttpClient()
            : base(new IdentityBrowserHandler())
        {
            Timeout = TimeSpan.FromSeconds(30);
        }

        private sealed class IdentityBrowserHandler : DelegatingHandler
        {
            public IdentityBrowserHandler()
                : base(new HttpClientHandler())
            {
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                request.SetBrowserRequestOption("redirect", "error");
                request.SetBrowserRequestCredentials(BrowserRequestCredentials.Omit);
                return base.SendAsync(request, cancellationToken);
            }
        }
    }
}
