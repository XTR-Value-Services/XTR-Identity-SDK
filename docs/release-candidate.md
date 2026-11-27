# Combined-consent release candidate RC5

Prepared November 26, 2026. NuGet **0.1.0-rc.5**; Python **0.1.0rc5**. Local review artifacts only: no public publication or production deployment is performed by this release preparation.

## Supported scope

All four SDKs support one startup-selected provider. MCS supports Authentication and Valuation through one combined consent and connection, with resource-specific API tokens and one rotating refresh credential. XTR is Authentication-only; no XTR Valuation service is offered. Samples explicitly reject XTR Valuation opt-in.

The candidate contains the tested combined-consent implementation from NuGet `0.1.0-combined.3` and Python `0.1.0rc4+combined`, with updated release metadata and documentation. The original 24-hour cutoff remains fixed across renewal. Existing independent connections are not silently merged: establish a new combined connection. SDKs provide Authentication API helpers and destination-restricted HTTP clients, not a typed Valuation SDK.

## Local installation

Extract the release bundle and set `$CandidatePackages` to its `packages` directory. Keep nuget.org available for public dependencies and map `Customer.Authentication.*` to the local candidate feed.

```powershell
dotnet nuget add source $CandidatePackages --name CustomerAuthenticationRC5
dotnet add package Customer.Authentication.Desktop --version 0.1.0-rc.5
# Or Customer.Authentication.BlazorServer / Customer.Authentication.BlazorWebAssembly.
python -m pip install "$CandidatePackages/customer_authentication_desktop-0.1.0rc5-py3-none-any.whl"
# Alternatively, install the source distribution:
python -m pip install "$CandidatePackages/customer_authentication_desktop-0.1.0rc5.tar.gz"
```

Each .NET platform package includes `Customer.Authentication.Core` transitively. The complete source archive contains the four SDKs, shared examples, tests, build scripts, and MIT/dependency notices. Use project references for .NET source installation or `python -m pip install ./python-desktop` for Python. See the platform quickstarts and [combined .NET configuration](combined-consent-dotnet.md).

## Provider onboarding

Obtain your own public client registration and approved organization grant. Configure the provider, assigned client ID, exact callback, resources, and scopes at startup. For combined MCS access, approve `authentication-api` and `valuation-api`, refresh capability, and the needed API scopes; request the corresponding `urn:xtr:*` resource identifiers through SDK configuration. Read-only samples add `valuation.plugins.read` and `valuation.models.read`. No client secret belongs in desktop or standalone browser code.

For WASM, approve the exact HTTPS origin on the web registration and wait for synchronization. Both APIs must permit its authenticated preflights. MCS Valuation now derives CORS approval from enabled, synchronized web registrations; it allows no wildcard origins, credentialed browser requests, or administrative-route CORS. Server registrations do not need browser origins for server-held API calls.

## Validation and live evidence

The bundle's `VALIDATION.json` and `reports` directory describe the exact RC5 checks and package hashes. Clean consumers use package references and a new NuGet cache. Python wheel/source installations use separate virtual environments. Protocol and browser fixtures exercise MCS and XTR, combined resource selection, rotating refresh, expiry, API errors, destination restrictions, and connection isolation. Package/source inspection and dependency/license audits are point-in-time checks, not an exhaustive security assessment.

Live production acceptance was performed on the preceding combined candidates, not claimed as a new RC5 production run:

| Platform | MCS combined consent | XTR |
| --- | --- | --- |
| Python desktop | Both APIs through one connection; issuer/business family verified | Authentication sign-in and reads; earlier renewal/revocation acceptance |
| .NET desktop | Both APIs, one browser flow, shared connection/refresh lineage verified | Authentication sign-in, profile and organization reads |
| Blazor Server | Both APIs and natural-expiry renewal; unchanged connection and cutoff | Authentication sign-in, profile and organization reads |
| WebAssembly | Both APIs, reload, natural-expiry renewal and duplicate-tab isolation | Authentication sign-in, profile and organization reads |

Prior XTR acceptance covers local logout and revocation where applicable. MCS revocation retests were explicitly waived; that waiver remains in effect. A full elapsed 24-hour live run, live optional directory scopes, and fresh live Connected Applications display acceptance for combined connections are not claimed. Controlled tests cover their protocol/business boundaries; a final non-destructive portal display spot check remains recommended before public release.

Windows is the accepted desktop platform. Blazor Server defaults to an in-memory single-instance store; multiple instances require shared session storage, atomic refresh coordination, and shared Data Protection keys. WASM requires session storage and Web Locks. Sample organization dropdowns reset when the component reloads or its organization list is refreshed; the connection remains reusable.

## Separate public release actions

Review the source snapshot and checksums, choose the public version, confirm NuGet/Python feed ownership and source hosting, and approve publication separately. If runtime source or dependencies change, rebuild and revalidate. No package publication, production deployment, registration mutation, or live customer sign-in is part of RC5 preparation.
