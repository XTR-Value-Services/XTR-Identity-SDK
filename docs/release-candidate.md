# XTR.Identity release candidate RC6

Prepared November 26, 2026. NuGet **0.1.0-rc.6**; Python **0.1.0rc6**. Local review artifacts only: no public publication or production deployment is performed by this release preparation.

## Supported scope

All four SDKs support one startup-selected provider. MCS supports Authentication and Valuation through one combined consent and connection, with resource-specific API tokens and one rotating refresh credential. XTR is Authentication-only; no XTR Valuation service is offered. Samples explicitly reject XTR Valuation opt-in.

This candidate renames the RC5 packages, namespaces, public types, startup methods, Python imports, and browser asset paths to XTR.Identity. See [migration](xtr-identity-migration.md). It preserves the combined-consent behavior previously accepted on NuGet `0.1.0-combined.3` and Python `0.1.0rc4+combined`. The original 24-hour cutoff remains fixed across renewal. Existing independent connections are not silently merged: establish a new combined connection. SDKs provide Authentication API helpers and destination-restricted HTTP clients, not a typed Valuation SDK.

## Local installation

Extract the release bundle and set `$CandidatePackages` to its `packages` directory. Keep nuget.org available for public dependencies and map `XTR.Identity.*` to the local candidate feed.

```powershell
dotnet nuget add source $CandidatePackages --name XtrIdentityRC6
dotnet add package XTR.Identity.Desktop --version 0.1.0-rc.6
# Or XTR.Identity.BlazorServer / XTR.Identity.BlazorWebAssembly.
python -m pip install "$CandidatePackages/xtr_identity-0.1.0rc6-py3-none-any.whl"
# Alternatively, install the source distribution:
python -m pip install "$CandidatePackages/xtr_identity-0.1.0rc6.tar.gz"
```

Each .NET platform package includes `XTR.Identity.Core` transitively. The complete source archive contains the four SDKs, shared examples, tests, build scripts, and MIT/dependency notices. Use project references for .NET source installation or `python -m pip install ./python-desktop` for Python. See the platform quickstarts and [combined .NET configuration](combined-consent-dotnet.md).

## Provider onboarding

Obtain your own public client registration and approved organization grant. Configure the provider, assigned client ID, exact callback, resources, and scopes at startup. For combined MCS access, approve `authentication-api` and `valuation-api`, refresh capability, and the needed API scopes; request the corresponding `urn:xtr:*` resource identifiers through SDK configuration. Read-only samples add `valuation.plugins.read` and `valuation.models.read`. No client secret belongs in desktop or standalone browser code.

For WASM, approve the exact HTTPS origin on the web registration and wait for synchronization. Both APIs must permit its authenticated preflights. MCS Valuation now derives CORS approval from enabled, synchronized web registrations; it allows no wildcard origins, credentialed browser requests, or administrative-route CORS. Server registrations do not need browser origins for server-held API calls.

## Validation and live evidence

The bundle's `VALIDATION.json`, `reports` directory, and checksums describe the exact RC6 artifacts. Three sample consumers and two protocol harnesses use package references and a new isolated NuGet cache. Python wheel/source installations use separate virtual environments. Protocol and browser fixtures exercise MCS and XTR, combined resource selection, rotating refresh, expiry, API errors, destination restrictions, and connection isolation. Installed Blazor samples verify the renamed route assemblies and static assets. Package inspection enforces the new names and repository metadata. Runtime dependency versions are unchanged; dependency advisory/license reviews belong to the preceding RC5 record, not a new RC6 audit.

Live production acceptance was performed on the preceding combined candidates, not claimed as a new RC6 production run:

| Platform | MCS combined consent | XTR |
| --- | --- | --- |
| Python desktop | Both APIs through one connection; issuer/business family verified | Authentication sign-in and reads; earlier renewal/revocation acceptance |
| .NET desktop | Both APIs, one browser flow, shared connection/refresh lineage verified | Authentication sign-in, profile and organization reads |
| Blazor Server | Both APIs and natural-expiry renewal; unchanged connection and cutoff | Authentication sign-in, profile and organization reads |
| WebAssembly | Both APIs, reload, natural-expiry renewal and duplicate-tab isolation | Authentication sign-in, profile and organization reads |

Prior XTR acceptance covers local logout and revocation where applicable. MCS revocation retests were explicitly waived; that waiver remains in effect. A full elapsed 24-hour live run, live optional directory scopes, and fresh live Connected Applications display acceptance for combined connections are not claimed. Controlled tests cover their protocol/business boundaries; a final non-destructive portal display spot check remains recommended before public release.

Windows is the accepted desktop platform. Blazor Server defaults to an in-memory single-instance store; multiple instances require shared session storage, atomic refresh coordination, and shared Data Protection keys. WASM requires session storage and Web Locks. Sample organization dropdowns reset when the component reloads or its organization list is refreshed; the connection remains reusable.

## Separate public release actions

Review the source snapshot and checksums, choose the public version, confirm NuGet/Python feed ownership and source hosting, and approve publication separately. If runtime source or dependencies change, rebuild and revalidate. No package publication, production deployment, registration mutation, or live customer sign-in is part of RC6 preparation.
