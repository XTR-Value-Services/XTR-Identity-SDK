namespace Customer.Authentication
{
    public enum CustomerProvider
    {
        Unspecified = -1,
        MCS,
        XTR
    }

    public sealed class CustomerResourceOptions
    {
        public string Resource { get; set; } = string.Empty;
        public Uri ApiBaseAddress { get; set; } = null!;
        public string[] Scopes { get; set; } = Array.Empty<string>();
    }

    public class CustomerAuthenticationOptions
    {
        public CustomerProvider Provider { get; set; } = CustomerProvider.Unspecified;
        public string ClientId { get; set; } = string.Empty;
        public Uri? Authority { get; set; }
        public Uri? ApiBaseAddress { get; set; }
        public string Resource { get; set; } = "urn:xtr:authentication-api";
        public string[] Scopes { get; set; } = new[]
        {
            "openid", "profile", "offline_access", "auth.profile.read", "auth.organizations.read"
        };

        /// <summary>Other APIs included in the same consent and rotating connection.</summary>
        public List<CustomerResourceOptions> AdditionalResources { get; set; } = new List<CustomerResourceOptions>();

        public string[] GetResources()
        {
            return new[] { Resource }.Concat(AdditionalResources.Select(Item => Item.Resource)).ToArray();
        }

        public string[] GetScopes()
        {
            return Scopes.Concat(AdditionalResources.SelectMany(Item => Item.Scopes)).Distinct(StringComparer.Ordinal).ToArray();
        }

        public string[] GetResourceScopes(string resource)
        {
            GetApiBaseAddress(resource);
            return GetScopes().Where(Scope => IsProtocolScope(Scope) || ScopeResource(Scope) == resource).ToArray();
        }

        public Uri GetApiBaseAddress(string resource)
        {
            if (resource == Resource)
            {
                return GetApiBaseAddress();
            }
            return AdditionalResources.SingleOrDefault(Item => Item.Resource == resource)?.ApiBaseAddress
                ?? throw new ArgumentException("The resource was not configured at startup.", nameof(resource));
        }

        public static bool IsProtocolScope(string scope)
        {
            return scope is "openid" or "profile" or "email" or "offline_access";
        }

        private static string? ScopeResource(string scope)
        {
            if (scope.StartsWith("auth.", StringComparison.Ordinal))
            {
                return "urn:xtr:authentication-api";
            }
            return scope.StartsWith("valuation.", StringComparison.Ordinal) ? "urn:xtr:valuation-api" : null;
        }

        public Uri GetAuthority()
        {
            return Authority ?? new Uri(Provider switch
            {
                CustomerProvider.MCS => "https://mcsaccount.azurewebsites.net/",
                CustomerProvider.XTR => "https://xtraccountserver-bah0h5bqfbb5cje8.centralus-01.azurewebsites.net/",
                _ => throw new ArgumentException("Select MCS or XTR before resolving provider endpoints.")
            });
        }

        public Uri GetApiBaseAddress()
        {
            return ApiBaseAddress ?? new Uri(Provider switch
            {
                CustomerProvider.MCS => "https://mooreauthenticationapi.azurewebsites.net/",
                CustomerProvider.XTR => "https://authenticationapi20260323130653-cvdjgqh9ffdqcpaz.centralus-01.azurewebsites.net/",
                _ => throw new ArgumentException("Select MCS or XTR before resolving provider endpoints.")
            });
        }

        public void Validate()
        {
            if (Provider is not (CustomerProvider.MCS or CustomerProvider.XTR) || string.IsNullOrWhiteSpace(ClientId) || ClientId.Length > 100)
            {
                throw new ArgumentException("Select MCS or XTR and supply the assigned client ID.");
            }
            ValidateAddress(GetAuthority(), nameof(Authority));
            ValidateAddress(GetApiBaseAddress(), nameof(ApiBaseAddress));
            if (!GetAuthority().AbsoluteUri.EndsWith("/", StringComparison.Ordinal)
                || !GetApiBaseAddress().AbsoluteUri.EndsWith("/", StringComparison.Ordinal))
            {
                throw new ArgumentException("Authority and API base addresses must end in a slash.");
            }
            if (Resource is not ("urn:xtr:authentication-api" or "urn:xtr:valuation-api")
                || Scopes is null || Scopes.Length == 0 || Scopes.Length > 32
                || !Scopes.Contains("openid", StringComparer.Ordinal)
                || Scopes.Any(Scope => string.IsNullOrWhiteSpace(Scope) || Scope.Any(char.IsWhiteSpace))
                || Scopes.Distinct(StringComparer.Ordinal).Count() != Scopes.Length)
            {
                throw new ArgumentException("Supply one supported resource and distinct scopes including openid.");
            }
            if (AdditionalResources is null || AdditionalResources.Count > 1
                || (AdditionalResources.Count > 0 && !Scopes.Contains("offline_access", StringComparer.Ordinal)))
            {
                throw new ArgumentException("Use distinct configured resources and approved offline_access for combined connections.");
            }
            foreach (CustomerResourceOptions Additional in AdditionalResources)
            {
                if (Additional is null || Additional.Resource is not ("urn:xtr:authentication-api" or "urn:xtr:valuation-api")
                    || Additional.ApiBaseAddress is null || Additional.Scopes is null || Additional.Scopes.Length == 0
                    || Additional.Scopes.Any(Scope => string.IsNullOrWhiteSpace(Scope) || Scope.Any(char.IsWhiteSpace)
                        || (!IsProtocolScope(Scope) && ScopeResource(Scope) != Additional.Resource))
                    || !Additional.Scopes.Any(Scope => !IsProtocolScope(Scope))
                    || Additional.Scopes.Distinct(StringComparer.Ordinal).Count() != Additional.Scopes.Length)
                {
                    throw new ArgumentException("Each additional API requires its configured destination and distinct matching API scopes.");
                }
                ValidateAddress(Additional.ApiBaseAddress, nameof(AdditionalResources));
                if (!Additional.ApiBaseAddress.AbsoluteUri.EndsWith("/", StringComparison.Ordinal))
                {
                    throw new ArgumentException("API base addresses must end in a slash.");
                }
            }
            if (GetResources().Distinct(StringComparer.Ordinal).Count() != GetResources().Length || GetScopes().Length > 32
                || !Scopes.Any(Scope => !IsProtocolScope(Scope))
                || Scopes.Any(Scope => !IsProtocolScope(Scope) && ScopeResource(Scope) != Resource))
            {
                throw new ArgumentException("Use distinct resources and primary API scopes belonging to the primary resource.");
            }
            if (Resource != "urn:xtr:authentication-api" && ApiBaseAddress is null)
            {
                throw new ArgumentException("An explicit API base address is required for other resources.");
            }
        }

        private static void ValidateAddress(Uri address, string name)
        {
            if (!address.IsAbsoluteUri || address.Scheme != Uri.UriSchemeHttps
                || !string.IsNullOrEmpty(address.UserInfo) || !string.IsNullOrEmpty(address.Fragment)
                || !string.IsNullOrEmpty(address.Query))
            {
                throw new ArgumentException("Use an absolute HTTPS address without credentials, query, or fragment.", name);
            }
        }
    }

    public interface ICustomerTokenProvider
    {
        Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default);
    }

    public interface ICustomerResourceTokenProvider : ICustomerTokenProvider
    {
        Task<string> GetAccessTokenAsync(string resource, CancellationToken cancellationToken = default);
    }

    public sealed class CustomerAuthenticationException : Exception
    {
        public string Code { get; }

        public CustomerAuthenticationException(string code, string message, Exception? innerException = null)
            : base(message, innerException)
        {
            Code = code;
        }
    }
}
