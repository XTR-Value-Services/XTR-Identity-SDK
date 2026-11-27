using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Customer.Authentication.BlazorServer
{
    internal sealed class CustomerAuthenticationEndpoint
    {
    }

    public sealed class CustomerIssuerBackchannelHandler : DelegatingHandler
    {
        private readonly Uri Authority;

        public CustomerIssuerBackchannelHandler(CustomerAuthenticationOptions options)
        {
            Authority = options.GetAuthority();
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            ValidateEndpoint(request.RequestUri?.AbsoluteUri, Authority);
            return base.SendAsync(request, cancellationToken);
        }

        internal static void ValidateConfiguration(OpenIdConnectConfiguration configuration, Uri authority)
        {
            if (configuration.Issuer != authority.AbsoluteUri)
            {
                throw new CustomerAuthenticationException("invalid_issuer", "Discovery returned an unexpected issuer.");
            }
            ValidateEndpoint(configuration.AuthorizationEndpoint, authority);
            ValidateEndpoint(configuration.TokenEndpoint, authority);
            if (!string.IsNullOrEmpty(configuration.JwksUri))
            {
                ValidateEndpoint(configuration.JwksUri, authority);
            }
            if (!string.IsNullOrEmpty(configuration.RevocationEndpoint))
            {
                ValidateEndpoint(configuration.RevocationEndpoint, authority);
            }
            if (!string.IsNullOrEmpty(configuration.PushedAuthorizationRequestEndpoint))
            {
                ValidateEndpoint(configuration.PushedAuthorizationRequestEndpoint, authority);
            }
        }

        internal static void ValidateEndpoint(string? endpoint, Uri authority)
        {
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out Uri? Address)
                || Address.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(Address.UserInfo)
                || !string.IsNullOrEmpty(Address.Fragment)
                || Address.GetLeftPart(UriPartial.Authority) != authority.GetLeftPart(UriPartial.Authority))
            {
                throw new CustomerAuthenticationException("invalid_endpoint", "Discovery returned an untrusted endpoint.");
            }
        }
    }
}
