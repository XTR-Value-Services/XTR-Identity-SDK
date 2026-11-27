# One consent for multiple APIs (.NET SDKs)

The source candidate supports one MCS application connection covering Authentication and Valuation. The backend and issuer must support combined consent before enabling this configuration. XTR continues supporting Authentication; it has no deployed Valuation API. Existing single-resource startup methods remain supported.

The application requests the union of its configured scopes in one authorization-code/PKCE browser flow. The customer approves the requested permissions and organizations together. The SDK then obtains separate access tokens for the configured API destinations using one rotating refresh credential. All resources share the connection's original absolute expiry, selected identity, logout and remote disconnect. A request for a second API never opens another browser or asks for additional consent.

## Startup

Keep Authentication as the primary resource with its default scopes; add Valuation:

```csharp
CustomerAuthenticationOptions Options = new CustomerAuthenticationOptions
{
    Provider = CustomerProvider.MCS,
    ClientId = "your-assigned-public-client-id"
};
Options.AdditionalResources.Add(new CustomerResourceOptions
{
    Resource = "urn:xtr:valuation-api",
    ApiBaseAddress = new Uri("https://moorecostestimator.com/"),
    Scopes = new[] { "valuation.plugins.read", "valuation.models.read" }
});
Options.Validate();
```

For Blazor Server, put the same `AdditionalResources.Add(...)` inside `AddCustomerAuthentication(Options => { ... })`. For standalone WebAssembly use `AddCustomerWebAssemblyAuthentication(Options => { ... })`. Their existing packaged account UI and routing hookup remain unchanged. Desktop uses `new DesktopAuthenticationClient(Options)` and calls `LoginAsync()` once.

Combined connections require `offline_access` in the primary scopes plus explicitly approved refresh capability in the client registration. Each resource needs its requested API scopes approved on the client and the applicable organization grants. Registration defines allowed permissions; it does not automatically consent to every registered scope. Startup rejects unknown/duplicate resources, mismatched scopes and unsafe API destinations.

## API clients

Use one authentication session for both API clients:

```csharp
using HttpClient Http = CustomerApiClient.CreateHttpClient();
using DesktopAuthenticationClient Connection = new DesktopAuthenticationClient(Options);
await Connection.LoginAsync();
CustomerApiClient Authentication = new CustomerApiClient(Http, Options, Connection);
CustomerApiClient Valuation = new CustomerApiClient(Http, Options, Connection, "urn:xtr:valuation-api");
CustomerProfile Profile = await Authentication.GetMeAsync();
using HttpResponseMessage Response = await Valuation.SendAsync(
    new HttpRequestMessage(HttpMethod.Get, "api/Plugins/Names"),
    organizationId: ApprovedOrganizationId);
Response.EnsureSuccessStatusCode();
```

In Blazor Server, inject `CustomerServerConnection`, `CustomerAuthenticationOptions`, and `IHttpClientFactory`; create the Valuation `CustomerApiClient` using the SDK's `CustomerAuthenticationDefaults.Backchannel` named HTTP client. In WebAssembly inject `ICustomerTokenProvider`, `CustomerAuthenticationOptions`, and `CustomerBrowserHttpClient`; pass those to the resource-selecting constructor. Browser transport refuses redirects. The SDK keeps destinations bound to startup configuration and chooses the corresponding token automatically. Authentication identity/organization helpers always use the configured Authentication API even if another resource is primary.

For custom transports, `ICustomerResourceTokenProvider.GetAccessTokenAsync(resource, cancellationToken)` exposes resource-specific acquisition. The parameter must match a startup-configured resource. Do not forward tokens to arbitrary URLs. Prefer `CustomerApiClient` for destination enforcement. No typed Valuation client is included.

## Renewal and disconnection

Concurrent requests across all resources share one refresh owner. Rotated credentials are replaced atomically; access tokens are cached separately per resource. Desktop keeps them in memory, Server keeps them in the server session store, and WebAssembly keeps them in the tab's protected refresh lifecycle using session storage plus Web Locks. Existing custom Server stores must persist all ticket tokens and continue enforcing the existing exclusive connection lease; per-resource credentials use token names suffixed with the resource while `refresh_token` remains shared.

`invalid_target` explicitly rejected before issuer redemption means that API is unavailable; the connection and refresh credential remain usable for other authorized APIs. Rejected or uncertain refresh responses clear the whole local connection. Ordinary API 401/403 responses do not trigger automatic refresh or replay application writes. Local logout clears all resource credentials. Disconnect revokes the common provider connection; it does not claim provider-wide logout. Desktop's `Session.AccessTokenExpiresAt` continues describing the primary API token.

Existing independent resource connections are not silently merged. Establish a new combined connection after the coordinated backend/issuer rollout. That first combined request requires consent; subsequent valid reuse preserves its original expiration. The source changes and local packages do not deploy providers or publish packages.

## Validation

Run the shared/server and desktop check executables, `npm test`, and both `node tests/browser-checks.mjs` and `node tests/combined-browser-checks.mjs` in `dotnet-blazor-webassembly` after `npm run build`. Combined fixtures exercise one browser flow, resource-bound access tokens, concurrent refresh rotation, reload/duplicate-tab behavior, target-specific denial, common disconnect and ambiguous refresh failure. They use controlled issuers and do not establish production acceptance.

## Updated samples and local candidate

Use NuGet `0.1.0-rc.5` from `artifacts/releases/0.1.0-rc.5/packages`. All three sample applications can read Authentication and Valuation using the same connection, without another sign-in for the second API. These are local candidates, not publicly published packages.

For WinForms, set `CUSTOMER_AUTH_PROVIDER=MCS`, your assigned `CUSTOMER_AUTH_CLIENT_ID`, and `CUSTOMER_AUTH_ENABLE_VALUATION=true`. For Server, configure `CustomerAuthentication__Provider=MCS`, your assigned `CustomerAuthentication__ClientId`, and `CustomerAuthentication__EnableValuation=true`. For WASM, set the corresponding `Provider`, `ClientId`, and `EnableValuation` values under `CustomerAuthentication` in its startup JSON. The opt-in adds only `valuation.plugins.read` and `valuation.models.read` for the fixed public MCS Valuation API base.

Sign in once, read the profile, load organizations, explicitly select an organization, and run Valuation reads. Samples perform only GET requests and report empty model lists without guessing a model ID. The organization list follows pagination. The WinForms Sign in action reuses a valid local connection; clearing local state requires a new browser flow.

For XTR, leave Valuation disabled and use an XTR registration. The samples reject XTR Valuation opt-in because XTR has no deployed Valuation API. Do not mix providers within one connection.

Browser prerequisites are separate from token acquisition: approve the exact WASM origin on the registration, and ensure **both** APIs accept its authenticated CORS preflights. Valuation must allow the approved origin and `Authorization`/`MCS-Organization-Id` headers on appropriate customer endpoints without wildcard origins or browser cookies. The MCS Valuation CORS update was deployed and verified on November 25, 2026. It reads exact approved origins from enabled, synchronized public web registrations with Valuation access. Live HTTP and browser transport checks passed; MCS WASM combined sign-in, reads, reload, renewal, and duplicate-tab isolation passed live acceptance. Server and desktop calls do not need browser CORS.

Revision 3 makes `CustomerBrowserHttpClient` available to external consumers and fixes a redundant anonymous authentication-state notification that erased the sample's connect message. Real authenticated-session changes still update the UI. The compiled WASM consumer now verifies both single-resource XTR and two-resource MCS authorization starts. Controlled checks passed: 291 shared/Server, 67 desktop, 13 browser unit tests, 19 browser scenario groups, 26 sample checks, and clean package-only builds for all three platforms. XTR live sign-in/profile/organizations passed on all three; MCS desktop live two-API reads passed with one browser flow. The two MCS Blazor registrations are enabled and synchronized, and the WASM Valuation CORS prerequisite is verified. MCS Blazor Server and WASM live combined sign-in and two-API acceptance passed; both also passed natural-expiry renewal.
