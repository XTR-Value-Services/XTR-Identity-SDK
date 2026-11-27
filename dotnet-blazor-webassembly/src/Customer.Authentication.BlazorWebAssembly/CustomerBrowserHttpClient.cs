using Microsoft.AspNetCore.Components.WebAssembly.Http;

namespace Customer.Authentication.BlazorWebAssembly
{
    /// <summary>Browser API transport that rejects redirects and omits browser credentials.</summary>
    public sealed class CustomerBrowserHttpClient : HttpClient
    {
        public CustomerBrowserHttpClient()
            : base(new CustomerBrowserHandler())
        {
            Timeout = TimeSpan.FromSeconds(30);
        }

        private sealed class CustomerBrowserHandler : DelegatingHandler
        {
            public CustomerBrowserHandler()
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
