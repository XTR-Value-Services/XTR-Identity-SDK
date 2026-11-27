# .NET 10 desktop SDK

**Combined-consent local candidate:** 0.1.0-rc.5. Select MCS or XTR at startup. MCS combined-consent and XTR Authentication-only live acceptance are recorded in the release guide. This candidate is not publicly published. See [combined connection setup](../docs/combined-consent-dotnet.md) and [provider selection](../docs/dual-provider.md).

Windows-first OIDC client for public MCS or XTR desktop integrations. Uses native
.NET networking, the system browser, S256 PKCE, and Microsoft IdentityModel for
discovery and signed ID-token validation. There is no XTR.Authentication dependency.

## Install and configure

After publication: `dotnet add package Customer.Authentication.Desktop`.
For source consumption, reference `Customer.Authentication.Desktop/Customer.Authentication.Desktop.csproj`.
The SDK depends on the independently packaged `Customer.Authentication.Core` project
in this repository. Nothing is published by the local build commands below.

```csharp
using Customer.Authentication;
using Customer.Authentication.Desktop;

CustomerAuthenticationOptions Options = new CustomerAuthenticationOptions
{
    Provider = CustomerProvider.XTR,
    ClientId = "your-approved-public-client-id"
};
using DesktopAuthenticationClient Authentication = new DesktopAuthenticationClient(Options);
using HttpClient Http = CustomerApiClient.CreateHttpClient();
CustomerApiClient Api = new CustomerApiClient(Http, Options, Authentication);
DesktopSession Session = await Authentication.LoginAsync();
CustomerProfile Profile = await Api.GetMeAsync();
await Authentication.DisconnectAsync();
```

Select `CustomerProvider.MCS` or `CustomerProvider.XTR` at startup. The client copies
configuration so later mutations do not change an active connection. Public issuer
and API presets are included; HTTPS overrides support approved test environments.
One connection may include multiple startup-configured resources under combined consent.
Both providers use `urn:xtr:authentication-api` for directory calls. MCS Valuation can
be added through `AdditionalResources` with its explicit API base and approved scopes.
The SDK obtains a separate access token for each API while sharing one refresh family.
XTR has no deployed Valuation API.

Register a native/public client and `http://127.0.0.1/callback` (or an explicit
registered port), with provider support for native loopback port variation. The
SDK binds an available loopback port before opening the browser. Provider-managed
registration, organization grants and scopes are prerequisites. The provider's
native-client and refresh changes must be deployed before using an older HTTPS-only,
no-refresh registration. No client secret belongs in the desktop application.
Provider registration uses `ApplicationType="native"`, `AllowRefreshTokens=true`,
and an approved `offline_access` scope for the default renewable session.

## Lifetime and API use

`LoginAsync(CancellationToken)` returns validated identity and expiry information.
`LoginTimeout` defaults to five minutes. `GetAccessTokenAsync` serializes refresh
when an access token has less than 30 seconds remaining; `RefreshAsync` explicitly
renews it. Refresh tokens rotate and remain only in memory. The session has a fixed
24-hour maximum and honors a shorter provider `connection_expires_at`. An ambiguous
refresh response or network failure clears the session; sign in again instead of
resending a potentially consumed token.

`SignOutAsync` clears local tokens. `DisconnectAsync` requests remote revocation,
then clears tokens even if revocation fails; a failure is surfaced to the caller.
Neither operation clears the provider's browser session. Process exit loses the
in-memory connection. Do not log tokens, authorization URLs, or callback query strings.

`CustomerApiClient` supplies the eight typed directory methods and a constrained
`SendAsync` for other approved resource calls. Organization-bound calls require
an explicit nonempty ID; the header is `MCS-Organization-Id` for either provider.
Only profile and organization scopes are requested by default. Request additional
scopes only when the provider has approved them. Use `CustomerApiClient.CreateHttpClient()`
to prevent bearer tokens being forwarded through redirects. Writes are never retried.

## Example, tests, packaging

Set `CUSTOMER_AUTH_CLIENT_ID`, optionally `CUSTOMER_AUTH_PROVIDER=XTR`, then run
`dotnet run --project examples/WinFormsSample`. The WinForms example requires Windows
and .NET 10 Desktop Runtime; the library itself targets `net10.0`.

From the repository root:

```powershell
dotnet build dotnet-desktop/tests/Customer.Authentication.Desktop.Checks
dotnet dotnet-desktop/tests/Customer.Authentication.Desktop.Checks/bin/Debug/net10.0/Customer.Authentication.Desktop.Checks.dll
dotnet pack shared/Customer.Authentication.Core -c Release -o artifacts/packages
dotnet pack dotnet-desktop/Customer.Authentication.Desktop -c Release -o artifacts/packages
```

The executable test harness uses generated signing keys, fake HTTPS provider
responses, and real local callbacks. It does not contact production. Test package
consumption by installing both generated packages from `artifacts/packages` into
a clean application. No package publication is performed. Source is MIT licensed.

## Combined Authentication and Valuation consent

The combined-consent source candidate adds `CustomerAuthenticationOptions.AdditionalResources`. Configure each additional API's `Resource`, HTTPS `ApiBaseAddress`, and `Scopes` at startup. One login approves all requested resources and uses one rotating refresh connection with separate API tokens. Existing single-resource setup remains supported. Combined setup requires approved `offline_access` and the matching backend/issuer rollout. See [combined .NET setup and API clients](../docs/combined-consent-dotnet.md). XTR has no deployed Valuation API; combined Authentication/Valuation testing uses MCS.
