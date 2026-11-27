using System.Text.Json;
using Customer.Authentication;

namespace Customer.Authentication.Examples
{
    public static class CombinedSample
    {
        public const string ValuationResource = "urn:xtr:valuation-api";

        public static void Configure(CustomerAuthenticationOptions options, string? enableValuation)
        {
            if (string.IsNullOrWhiteSpace(enableValuation))
            {
                return;
            }
            if (!bool.TryParse(enableValuation, out bool Enabled))
            {
                throw new ArgumentException("EnableValuation must be true or false.");
            }
            if (!Enabled)
            {
                return;
            }
            if (options.Provider != CustomerProvider.MCS)
            {
                throw new ArgumentException("XTR supports Authentication only. Use MCS for the combined Valuation sample.");
            }
            options.AdditionalResources.Add(new CustomerResourceOptions
            {
                Resource = ValuationResource,
                ApiBaseAddress = new Uri("https://moorecostestimator.com/"),
                Scopes = new[] { "valuation.plugins.read", "valuation.models.read" }
            });
        }

        public static async Task<CustomerOrganization[]> LoadOrganizationsAsync(CustomerApiClient api, CancellationToken cancellationToken = default)
        {
            List<CustomerOrganization> Organizations = new List<CustomerOrganization>();
            HashSet<string> Cursors = new HashSet<string>(StringComparer.Ordinal);
            string? Cursor = null;
            do
            {
                CustomerPage<CustomerOrganization> Page = await api.GetOrganizationsAsync(Cursor, cancellationToken);
                Organizations.AddRange(Page.Items);
                Cursor = Page.NextCursor;
                if (Cursor is not null && !Cursors.Add(Cursor))
                {
                    throw new CustomerAuthenticationException("invalid_page", "The organization list returned a repeated page.");
                }
            }
            while (Cursor is not null);
            return Organizations.ToArray();
        }

        public static async Task<string> ReadValuationAsync(CustomerApiClient api, Guid organizationId, CancellationToken cancellationToken = default)
        {
            if (organizationId == Guid.Empty)
            {
                return "Load organizations and select an approved organization first.";
            }
            List<string> Results = new List<string>();
            using (JsonDocument Plugins = await ReadJsonAsync(api, "api/Plugins/Names", organizationId, cancellationToken))
            {
                Results.Add($"Plugins: HTTP 200, {Property(Plugins.RootElement, "PluginNames").GetArrayLength()} names.");
            }
            foreach (string Kind in new[] { "Structural", "Improvement" })
            {
                using JsonDocument Models = await ReadJsonAsync(api, "api/Rates/" + Kind, organizationId, cancellationToken);
                JsonElement Own = Property(Models.RootElement, Kind == "Structural" ? "OrganizationStructuralSeries" : "SeriesList");
                JsonElement Defaults = Property(Models.RootElement, Kind == "Structural" ? "DefaultStructuralSeries" : "DefaultSeriesList");
                Results.Add($"{Kind} models: HTTP 200, {Own.GetArrayLength()} organization and {Defaults.GetArrayLength()} shared models.");
                JsonElement Available = Own.GetArrayLength() > 0 ? Own : Defaults;
                if (Available.GetArrayLength() == 0)
                {
                    Results.Add($"{Kind} rates: skipped; no model returned.");
                    continue;
                }
                Guid ModelId = Property(Available[0], "ID").GetGuid();
                using JsonDocument Rates = await ReadJsonAsync(api, "api/Rates/" + Kind + "/" + ModelId.ToString("D"), organizationId, cancellationToken);
                if (Property(Rates.RootElement, "SeriesID").GetGuid() != ModelId)
                {
                    throw new CustomerAuthenticationException("invalid_response", "The API returned rates for a different model.");
                }
                Results.Add($"{Kind} rates: HTTP 200; model identity verified.");
            }
            return string.Join(Environment.NewLine, Results);
        }

        private static async Task<JsonDocument> ReadJsonAsync(CustomerApiClient api, string path, Guid organizationId, CancellationToken cancellationToken)
        {
            using HttpRequestMessage Request = new HttpRequestMessage(HttpMethod.Get, path);
            using HttpResponseMessage Response = await api.SendAsync(Request, organizationId, cancellationToken);
            Response.EnsureSuccessStatusCode();
            using Stream Content = await Response.Content.ReadAsStreamAsync(cancellationToken);
            return await JsonDocument.ParseAsync(Content, cancellationToken: cancellationToken);
        }

        private static JsonElement Property(JsonElement element, string name)
        {
            foreach (JsonProperty Property in element.EnumerateObject())
            {
                if (string.Equals(Property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return Property.Value;
                }
            }
            throw new CustomerAuthenticationException("invalid_response", "The API response omitted an expected field: " + name);
        }
    }
}
