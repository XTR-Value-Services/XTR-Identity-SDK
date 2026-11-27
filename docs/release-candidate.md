# XTR.Identity release candidate RC6

Published November 26, 2026 (Pacific): NuGet **0.1.0-rc.6** and Python **0.1.0rc6**. Both registries completed successfully in the [publishing workflow](https://github.com/XTR-Value-Services/XTR-Identity-SDK/actions/runs/45956173004). The published source revision is [`821dd1a`](https://github.com/XTR-Value-Services/XTR-Identity-SDK/commit/821dd1ac278e8dce43d710ec3f4b786aef142646). RC6 remains a prerelease. Package publication did not deploy provider applications.

## Supported scope

All four SDKs support one startup-selected provider. MCS supports Authentication and Valuation through one combined consent and connection, with resource-specific API tokens and one rotating refresh credential. XTR is Authentication-only; no XTR Valuation service is offered. Samples explicitly reject XTR Valuation opt-in.

This candidate renames the RC5 packages, namespaces, public types, startup methods, Python imports, and browser asset paths to XTR.Identity. See [migration](xtr-identity-migration.md). It preserves the combined-consent behavior previously accepted on NuGet `0.1.0-combined.3` and Python `0.1.0rc4+combined`. The original 24-hour cutoff remains fixed across renewal. Existing independent connections are not silently merged: establish a new combined connection. SDKs provide Authentication API helpers and destination-restricted HTTP clients, not a typed Valuation SDK.

## Install from public registries

In your .NET 10 application project, install the appropriate platform package:

```powershell
dotnet add package XTR.Identity.Desktop --version 0.1.0-rc.6
# Or XTR.Identity.BlazorServer / XTR.Identity.BlazorWebAssembly with the same version.
python -m pip install xtr-identity==0.1.0rc6
```

Packages: [Core](https://www.nuget.org/packages/XTR.Identity.Core/0.1.0-rc.6), [Desktop](https://www.nuget.org/packages/XTR.Identity.Desktop/0.1.0-rc.6), [Blazor Server](https://www.nuget.org/packages/XTR.Identity.BlazorServer/0.1.0-rc.6), [WebAssembly](https://www.nuget.org/packages/XTR.Identity.BlazorWebAssembly/0.1.0-rc.6), and [Python](https://pypi.org/project/xtr-identity/0.1.0rc6/).

Use nuget.org / PyPI for public installation. If you previously configured source mapping that restricts `XTR.Identity.*` to a local candidate feed, update that mapping to use nuget.org when consuming the published packages.

## Optional local installation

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

The local preparation bundle's `VALIDATION.json`, reports, and checksums describe those local artifacts. The publishing workflow above identifies the public release build; its `sdk-packages` and `package-inspection` artifacts are the publication evidence. Local build hashes are not asserted to match the independently built registry uploads. Three sample consumers and two protocol harnesses use package references and a new isolated NuGet cache. Python wheel/source installations use separate virtual environments. Protocol and browser fixtures exercise MCS and XTR, combined resource selection, rotating refresh, expiry, API errors, destination restrictions, and connection isolation. Installed Blazor samples verify the renamed route assemblies and static assets. Package inspection enforces the new names and repository metadata. Runtime dependency versions are unchanged; dependency advisory/license reviews belong to the preceding RC5 record, not a new RC6 audit.

Live production acceptance was performed on the preceding combined candidates, not claimed as a new RC6 production run:

| Platform | MCS combined consent | XTR |
| --- | --- | --- |
| Python desktop | Both APIs through one connection; issuer/business family verified | Authentication sign-in and reads; earlier renewal/revocation acceptance |
| .NET desktop | Both APIs, one browser flow, shared connection/refresh lineage verified | Authentication sign-in, profile and organization reads |
| Blazor Server | Both APIs and natural-expiry renewal; unchanged connection and cutoff | Authentication sign-in, profile and organization reads |
| WebAssembly | Both APIs, reload, natural-expiry renewal and duplicate-tab isolation | Authentication sign-in, profile and organization reads |

Prior XTR acceptance covers local logout and revocation where applicable. MCS revocation retests were explicitly waived; that waiver remains in effect. A full elapsed 24-hour live run, live optional directory scopes, and fresh live Connected Applications display acceptance for combined connections are not claimed. Controlled tests cover their protocol/business boundaries; a non-destructive portal display spot check remains recommended before promoting RC6 to a stable release.

Windows is the accepted desktop platform. Blazor Server defaults to an in-memory single-instance store; multiple instances require shared session storage, atomic refresh coordination, and shared Data Protection keys. WASM requires session storage and Web Locks. Sample organization dropdowns reset when the component reloads or its organization list is refreshed; the connection remains reusable.

## Publication record and next releases

All four NuGet packages and the Python wheel/source distribution are published. Registry metadata was checked after the workflow succeeded; that availability check is not a fresh production sign-in or an additional clean-consumer installation from the public feeds.

The initial PyPI job failed with `invalid-publisher`. Recreating the matching publisher and rerunning the failed job completed publication; NuGet had already succeeded. See [publishing](publishing.md) for future release and retry instructions.

Documentation-only updates after the published source revision do not change the released package files. Package-embedded README files retain their build-time text; the repository quickstarts provide current installation guidance. Create any RC6 GitHub tag/release from the published source revision above, not a later documentation commit. GitHub release/tag creation is separate from these documentation updates.

For changed package contents, prepare a new version, rebuild, and revalidate before publication. Production deployments, client registration changes, and new live acceptance remain separate actions.
