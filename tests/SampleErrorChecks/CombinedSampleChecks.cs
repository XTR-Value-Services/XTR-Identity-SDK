using System.Net;
using System.Net.Http.Json;
using Customer.Authentication;
using Customer.Authentication.Examples;

namespace ErrorMessageChecks
{
    internal static class CombinedSampleChecks
    {
        public static async Task<int> RunAsync()
        {
            CustomerAuthenticationOptions Xtr = new CustomerAuthenticationOptions { Provider = CustomerProvider.XTR, ClientId = "sample-check" };
            CombinedSample.Configure(Xtr, "false");
            Xtr.Validate();
            if (Xtr.GetResources().Length != 1)
            {
                throw new InvalidOperationException("XTR must remain Authentication-only.");
            }
            try
            {
                CombinedSample.Configure(Xtr, "true");
                throw new InvalidOperationException("XTR Valuation opt-in was accepted.");
            }
            catch (ArgumentException)
            {
            }

            CustomerAuthenticationOptions Mcs = new CustomerAuthenticationOptions { Provider = CustomerProvider.MCS, ClientId = "sample-check" };
            CombinedSample.Configure(Mcs, "true");
            Mcs.Validate();
            if (Mcs.GetResources().Length != 2 || Mcs.GetScopes().Length != 7)
            {
                throw new InvalidOperationException("Unexpected combined permissions.");
            }
            Fixture Handler = new Fixture();
            using HttpClient Http = new HttpClient(Handler);
            CustomerApiClient Valuation = new CustomerApiClient(Http, Mcs, Handler, CombinedSample.ValuationResource);
            string Empty = await CombinedSample.ReadValuationAsync(Valuation, Guid.Empty);
            if (Handler.Requests != 0 || !Empty.Contains("select"))
            {
                throw new InvalidOperationException("An explicit organization selection is required.");
            }
            string Report = await CombinedSample.ReadValuationAsync(Valuation, Fixture.Organization);
            if (Handler.Requests != 4 || !Report.Contains("Structural rates: HTTP 200") || !Report.Contains("Improvement rates: skipped"))
            {
                throw new InvalidOperationException("Read-only Valuation response or empty-model handling failed.");
            }
            CustomerApiClient Authentication = new CustomerApiClient(Http, Mcs, Handler);
            CustomerOrganization[] Organizations = await CombinedSample.LoadOrganizationsAsync(Authentication);
            if (Organizations.Length != 2 || Handler.Requests != 6)
            {
                throw new InvalidOperationException("Organization pagination failed.");
            }
            Handler.RepeatCursor = true;
            try
            {
                await CombinedSample.LoadOrganizationsAsync(Authentication);
                throw new InvalidOperationException("Repeated cursor was accepted.");
            }
            catch (CustomerAuthenticationException Failure) when (Failure.Code == "invalid_page")
            {
            }
            Console.WriteLine("PASS combined sample: XTR-only guard, MCS scopes, organization selection, API token binding, read-only models/rates and pagination.");
            return 7;
        }

        private sealed class Fixture : HttpMessageHandler, ICustomerResourceTokenProvider
        {
            public static readonly Guid Organization = Guid.Parse("11111111-1111-1111-1111-111111111111");
            private static readonly Guid Model = Guid.Parse("22222222-2222-2222-2222-222222222222");
            public int Requests { get; private set; }
            public bool RepeatCursor { get; set; }

            public Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default)
            {
                return GetAccessTokenAsync("urn:xtr:authentication-api", cancellationToken);
            }

            public Task<string> GetAccessTokenAsync(string resource, CancellationToken cancellationToken = default)
            {
                return Task.FromResult(resource == CombinedSample.ValuationResource ? "fixture-valuation" : "fixture-authentication");
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Requests++;
                if (request.Method != HttpMethod.Get)
                {
                    throw new InvalidOperationException("The sample must only read.");
                }
                bool IsValuation = request.RequestUri!.Host == "moorecostestimator.com";
                string Expected = IsValuation ? "fixture-valuation" : "fixture-authentication";
                if (request.Headers.Authorization?.Parameter != Expected)
                {
                    throw new InvalidOperationException("Wrong API credential.");
                }
                if (IsValuation && request.Headers.GetValues("MCS-Organization-Id").Single() != Organization.ToString("D"))
                {
                    throw new InvalidOperationException("The selected organization was not sent.");
                }
                object Payload = request.RequestUri.AbsolutePath switch
                {
                    "/api/Plugins/Names" => new { PluginNames = new[] { "Fixture plugin" } },
                    "/api/Rates/Structural" => new { OrganizationStructuralSeries = new[] { new { ID = Model, SeriesName = "Fixture model" } }, DefaultStructuralSeries = Array.Empty<object>() },
                    "/api/Rates/Structural/22222222-2222-2222-2222-222222222222" => new { SeriesID = Model, Rates = new { } },
                    "/api/Rates/Improvement" => new { SeriesList = Array.Empty<object>(), DefaultSeriesList = Array.Empty<object>() },
                    "/api/Integrations/v1/Organizations" => new CustomerPage<CustomerOrganization>(
                        new[] { new CustomerOrganization(Organization, "Fixture organization") },
                        RepeatCursor || string.IsNullOrEmpty(request.RequestUri.Query) ? "page-two" : null),
                    _ => throw new InvalidOperationException("Unexpected destination.")
                };
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Payload) });
            }
        }
    }
}
