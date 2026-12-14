# Release notes

## RC8 — workload API keys

RC8 targets .NET 10 and Python 3.11+. The NuGet version is `0.1.0-rc.8` for [Core](https://www.nuget.org/packages/XTR.Identity.Core), [Desktop](https://www.nuget.org/packages/XTR.Identity.Desktop), [Blazor Server](https://www.nuget.org/packages/XTR.Identity.BlazorServer) and [Blazor WebAssembly](https://www.nuget.org/packages/XTR.Identity.BlazorWebAssembly). The PyPI version is [xtr-identity](https://pypi.org/project/xtr-identity/) `0.1.0rc8`.

### What changed

- Python adds `WorkloadClient`. .NET adds `WorkloadApiClient` in Core. Trusted services can call workload-enabled APIs without interactive sign-in, consent or token refresh. See [setup and examples](workload-api-keys.md).
- Each request requires a target organization GUID. Clients restrict requests to the configured HTTPS API, reject redirects and prevent callers from overriding authentication, organization or host headers.
- Desktop and Blazor Server now require `Microsoft.Bcl.Cryptography` 10.0.16 or later. The updated Blazor WebAssembly dependencies resolve `Microsoft.Extensions.Validation` 10.0.16. These updates address [CVE-2026-128145](https://github.com/advisories/GHSA-jhxf-6qff-p2jg) and [CVE-2026-136568](https://github.com/advisories/GHSA-rqwp-67g9-2w53).

### Upgrading from RC7

Existing interactive registrations, callbacks and scopes remain valid. Use the [RC8 install commands](../README.md#install-rc8) for your platform. Python now rejects non-string HTTP header names and URLs containing an empty username. Keep workload credentials on a trusted host. Blazor WebAssembly cannot use workload keys.

### Workload access and validation

An active grant requires at least one eligible, licensed application permission for the target organization. A valid key alone cannot authorize an organization read. The `Organizations`, `Organization` and `Access` endpoints under `api/Integrations/v1` require a signed-in user.

| Live RC8 check | Python and .NET results |
| --- | --- |
| MCS request context | Both received HTTP 200 and verified the same workload and target organization. |
| XTR request context | Both authenticated the key and received HTTP 403 because the target lacked an active grant. No eligible application was available to test a successful XTR grant. |
| XTR user-only organization and access routes | Both received HTTP 401 when supplying a workload key. |

These checks covered the Authentication API. Product-specific authorization remains outside this validation.

## RC7 — documentation update

Package versions: NuGet `0.1.0-rc.7` and PyPI `0.1.0rc7` (prerelease).

Packages: [Core](https://www.nuget.org/packages/XTR.Identity.Core/0.1.0-rc.7), [Desktop](https://www.nuget.org/packages/XTR.Identity.Desktop/0.1.0-rc.7), [Blazor Server](https://www.nuget.org/packages/XTR.Identity.BlazorServer/0.1.0-rc.7), [WebAssembly](https://www.nuget.org/packages/XTR.Identity.BlazorWebAssembly/0.1.0-rc.7), and [Python](https://pypi.org/project/xtr-identity/0.1.0rc7/).

- Revised package READMEs focus on installation, application registration, API use, and hosting requirements.
- Documentation links use full GitHub URLs so they work from package registry pages.
- Added developer-facing registration and source-build guides.
- No runtime behavior or public API changes from RC6. Existing RC6 application configuration and registrations remain valid.

## RC6

Available on NuGet.org as `0.1.0-rc.6` and PyPI as `0.1.0rc6`. RC6 is a prerelease.

Packages: [Core](https://www.nuget.org/packages/XTR.Identity.Core/0.1.0-rc.6), [Desktop](https://www.nuget.org/packages/XTR.Identity.Desktop/0.1.0-rc.6), [Blazor Server](https://www.nuget.org/packages/XTR.Identity.BlazorServer/0.1.0-rc.6), [WebAssembly](https://www.nuget.org/packages/XTR.Identity.BlazorWebAssembly/0.1.0-rc.6), and [Python](https://pypi.org/project/xtr-identity/0.1.0rc6/).

### Features

- Python desktop, .NET desktop, Blazor Server, and standalone Blazor WebAssembly integrations.
- Startup selection of MCS or XTR.
- Combined Authentication and Valuation consent for MCS, with one connection and separate API access tokens. XTR supports Authentication only.
- Profile and organization helpers, optional directory reads, organization selection, and authenticated HTTP access restricted to configured API destinations.
- Access-token renewal within a fixed connection lifetime, local sign-out, and remote disconnect.
- Packaged account UI for the Blazor SDKs and examples for all four platforms.

### Migration

RC6 uses the `XTR.Identity.*` NuGet names and the `xtr-identity` Python distribution (`xtr_identity` import). Applications built against the earlier names need source and configuration updates; see [migration](xtr-identity-migration.md).

### Requirements and limitations

- .NET 10 or Python 3.11+, with Windows as the supported desktop platform for this release.
- An approved client registration and organization access; see [application registration](application-registration.md).
- Desktop sessions are memory-only and end when the process exits.
- Blazor Server's default session store supports one application instance. Multiple instances require a shared store with atomic refresh coordination and shared Data Protection keys.
- WebAssembly requires HTTPS, session storage, and Web Locks. A duplicated tab must establish its own connection.
- Connections end after at most 24 hours, or earlier when revoked or otherwise invalidated. Rejected or uncertain refresh responses require sign-in again.
- Local sign-out and remote disconnect are distinct; neither clears the provider's browser login session.
- The SDK supplies resource-bound HTTP access but no typed Valuation client.

See the [platform quickstarts](../README.md) for installation and integration.
