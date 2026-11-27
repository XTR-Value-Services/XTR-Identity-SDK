using System.Security.Claims;

namespace Customer.Authentication.Desktop
{
    /// <summary>The validated identity and lifetime of the current in-memory connection.</summary>
    public sealed class DesktopSession
    {
        public ClaimsPrincipal User { get; }
        public DateTimeOffset AccessTokenExpiresAt { get; }
        public DateTimeOffset SessionExpiresAt { get; }
        internal string AccessToken { get; }
        internal string? RefreshToken { get; }
        internal string Nonce { get; }
        internal string? AuthenticationTime { get; }
        internal string? AuthorizedParty { get; }
        internal string[] Scopes { get; }

        internal DesktopSession(
            ClaimsPrincipal user,
            string accessToken,
            string? refreshToken,
            DateTimeOffset accessTokenExpiresAt,
            DateTimeOffset sessionExpiresAt,
            string nonce,
            string[] scopes)
        {
            User = user;
            AccessToken = accessToken;
            RefreshToken = refreshToken;
            AccessTokenExpiresAt = accessTokenExpiresAt;
            SessionExpiresAt = sessionExpiresAt;
            Nonce = nonce;
            Scopes = scopes;
            AuthenticationTime = user.FindFirst("auth_time")?.Value;
            AuthorizedParty = user.FindFirst("azp")?.Value;
        }
    }

}
