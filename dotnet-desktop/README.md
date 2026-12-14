# .NET 10 desktop SDK

[XTR.Identity.Desktop 0.1.0-rc.8](https://www.nuget.org/packages/XTR.Identity.Desktop). Select MCS or XTR at startup. MCS supports combined Authentication and Valuation connections. XTR supports Authentication only. See [combined connection setup](https://github.com/XTR-Value-Services/XTR-Identity-SDK/blob/main/docs/combined-consent-dotnet.md) and [provider selection](https://github.com/XTR-Value-Services/XTR-Identity-SDK/blob/main/docs/dual-provider.md).

Keep managed workload keys out of distributed desktop applications. For unattended jobs, run `WorkloadApiClient` in a trusted service. See [workload API keys](https://github.com/XTR-Value-Services/XTR-Identity-SDK/blob/main/docs/workload-api-keys.md).

Windows-first OIDC client for public MCS or XTR desktop integrations. Uses native
.NET networking, the system browser, S256 PKCE, and Microsoft IdentityModel for
discovery and signed ID-token validation.

## Install and configure

Install from NuGet.org: `dotnet add package XTR.Identity.Desktop --version 0.1.0-rc.8`.
For source consumption, reference `XTR.Identity.Desktop/XTR.Identity.Desktop.csproj`.
The SDK depends on the independently packaged `XTR.Identity.Core` project
in this repository. Nothing is published by the local build commands below.

```csharp
using XTR.Identity;
using XTR.Identity.Desktop;

XtrIdentityOptions Options = new XtrIdentityOptions
{
    Provider = IdentityProvider.XTR,
    ClientId = "your-approved-public-client-id"
};
using DesktopAuthenticationClient Authentication = new DesktopAuthenticationClient(Options);
using HttpClient Http = IdentityApiClient.CreateHttpClient();
IdentityApiClient Api = new IdentityApiClient(Http, Options, Authentication);
DesktopSession Session = await Authentication.LoginAsync();
IdentityProfile Profile = await Api.GetMeAsync();
await Authentication.DisconnectAsync();
```

Select `IdentityProvider.MCS` or `IdentityProvider.XTR` at startup. The client copies
configuration so later mutations do not change an active connection. Public issuer
and API presets are included; HTTPS overrides support approved test environments.
One connection may include multiple startup-configured resources under combined consent.
Both providers use `urn:xtr:authentication-api` for directory calls. MCS Valuation can
be added through `AdditionalResources` with its explicit API base and approved scopes.
The SDK obtains a separate access token for each API while sharing one refresh family.
XTR supports Authentication only.

Register a native/public client and `http://127.0.0.1/callback`, with provider
support for native loopback port variation. The
SDK binds an available loopback port before opening the browser. Provider-managed
registration, organization grants and scopes are prerequisites. Request native-loopback
and refresh approval, including `offline_access`, for the default renewable session.
No client secret belongs in the desktop application. See [application registration](https://github.com/XTR-Value-Services/XTR-Identity-SDK/blob/main/docs/application-registration.md).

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

`IdentityApiClient` supplies the eight typed directory methods and a constrained
`SendAsync` for other approved resource calls. Organization-bound calls require
an explicit nonempty ID; the header is `MCS-Organization-Id` for either provider.
Only profile and organization scopes are requested by default. Request additional
scopes only when the provider has approved them. Use `IdentityApiClient.CreateHttpClient()`
to prevent bearer tokens being forwarded through redirects. Writes are never retried.

## Example, tests, packaging

Set both `XTR_IDENTITY_CLIENT_ID` and `XTR_IDENTITY_PROVIDER` (`MCS` or `XTR`), then run
`dotnet run --project examples/WinFormsSample --no-launch-profile` from this directory. The WinForms example requires Windows
and .NET 10 Desktop Runtime; the library itself targets `net10.0`.

From the repository root:

```powershell
dotnet build dotnet-desktop/tests/XTR.Identity.Desktop.Checks
dotnet dotnet-desktop/tests/XTR.Identity.Desktop.Checks/bin/Debug/net10.0/XTR.Identity.Desktop.Checks.dll
dotnet pack shared/XTR.Identity.Core -c Release -o artifacts/packages
dotnet pack dotnet-desktop/XTR.Identity.Desktop -c Release -o artifacts/packages
```

The executable test harness uses generated signing keys, fake HTTPS provider
responses, and real local callbacks. It does not contact production. Test package
consumption by installing both generated packages from `artifacts/packages` into
a clean application. No package publication is performed. Source is MIT licensed.

## Combined Authentication and Valuation consent

Use `XtrIdentityOptions.AdditionalResources` to configure each additional API's `Resource`, HTTPS `ApiBaseAddress`, and `Scopes` at startup. One login approves all requested resources and uses one connection with separate API tokens. Request refresh approval and the required resource permissions when registering the application. See [combined .NET setup](https://github.com/XTR-Value-Services/XTR-Identity-SDK/blob/main/docs/combined-consent-dotnet.md) and [application registration](https://github.com/XTR-Value-Services/XTR-Identity-SDK/blob/main/docs/application-registration.md). Valuation access is available through MCS; XTR supports Authentication only.
