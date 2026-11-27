using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;

namespace Customer.Authentication.BlazorWebAssembly
{
    public sealed class CustomerBrowserOptions : OidcProviderOptions
    {
        [JsonPropertyName("loadUserInfo")]
        public bool LoadUserInfo { get; set; }

        [JsonPropertyName("automaticSilentRenew")]
        public bool AutomaticSilentRenew { get; set; }

        [JsonPropertyName("monitorSession")]
        public bool MonitorSession { get; set; }

        [JsonPropertyName("customerResource")]
        public string Resource { get; set; } = "urn:xtr:authentication-api";

        [JsonPropertyName("customerResources")]
        public string[] Resources { get; set; } = Array.Empty<string>();

        [JsonPropertyName("customerResourceScopes")]
        public Dictionary<string, string[]> ResourceScopes { get; set; } = new Dictionary<string, string[]>();

        [JsonPropertyName("customerRevocationEndpoint")]
        public string RevocationEndpoint { get; set; } = string.Empty;
    }
}
