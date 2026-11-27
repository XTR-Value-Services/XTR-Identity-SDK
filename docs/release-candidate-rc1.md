> Historical record: package names and versions below predate XTR.Identity. For current names, see [migration](xtr-identity-migration.md).

# Historical RC1 record — superseded by RC5

See [current release candidate](release-candidate.md). The statements below describe the November 24 RC1 release only.

# XTR-only release candidate

Prepared November 24, 2026. NuGet version **0.1.0-rc.1**; Python version **0.1.0rc1**. These are local candidate artifacts, not public releases.

## Supported release scope

This candidate targets XTR on Windows with Python desktop, .NET 10 desktop, .NET 10 Blazor Server, and standalone .NET 10 Blazor WebAssembly. MCS presets and controlled-fixture coverage remain in the implementation, but MCS production rollout and live acceptance are deferred. Do not advertise this candidate as production-accepted for MCS.

XTR live acceptance covered sign-in/consent, profile and organization reads, renewal with rotating refresh tokens, and SDK/portal revocation. Blazor Server and WebAssembly passed local logout. WebAssembly also passed same-tab reload persistence and duplicate-tab isolation. Python live acceptance was confirmed by the operator. Tokens and private customer evidence are not included in the distributable source.

The fixed 24-hour cutoff was checked during live renewal; an entire 24-hour elapsed live run was not performed. Controlled tests cover expiry, rejected renewal, concurrency, scope and destination restrictions, and unavailable services. Optional directory scopes were not approved for the live acceptance registrations, so their live coverage is not claimed. Original portal-revocation UI messages were generic; provider records established revocation. The improved sample messages are verified by controlled checks of the actual compiled sample handlers.

## Changes in this candidate

- Fixed the missing Razor browser-event import in the WebAssembly class library. Connect, organization selection, logout, and disconnect controls now bind Blazor events.
- Added a compiled Connect-button regression that intercepts provider discovery and authorization. It verifies the configured client/callback/resource/scopes, state, nonce, and S256 PKCE without production sign-in.
- Desktop, Server, and WebAssembly samples distinguish HTTP 401, HTTP 403, transport failures, other HTTP responses, and timeout/cancellation. They do not refresh on permission denial or replay application writes.
- Added checks that compile the actual sample source and exercise its error handlers through the installed SDK API client with synthetic HTTP responses.

## Install the local candidate

Use the candidate's `packages` directory as a local feed. Set `$CandidatePackages` to its absolute path; keep nuget.org configured for public dependencies.

```powershell
dotnet nuget add source $CandidatePackages --name XtrCandidate
dotnet add package Customer.Authentication.Desktop --version 0.1.0-rc.1
# Or Customer.Authentication.BlazorServer / Customer.Authentication.BlazorWebAssembly.
python -m pip install "$CandidatePackages/customer_authentication_desktop-0.1.0rc1-py3-none-any.whl"
# A clean source-distribution install is also supported:
python -m pip install "$CandidatePackages/customer_authentication_desktop-0.1.0rc1.tar.gz"
```

Each .NET platform package brings `Customer.Authentication.Core` transitively. Use an assigned public XTR client ID and approved scopes/organization grants. Examples contain public development registration IDs only; obtain your own registration. Keep browser callbacks and CORS origins exact. Package installation does not provision registrations.

For source installs, extract the source archive and use the platform quickstarts with project references (or `pip install ./python-desktop`). The source is MIT licensed. Review `THIRD-PARTY-NOTICES.md` and the complete browser dependency notices shipped with the WASM assets.

## Candidate verification

The candidate was built into a new output directory and installed through a new NuGet cache. Consumer projects contain package references rather than private/source project references. Python wheel and source distribution were installed separately in fresh virtual environments.

| Check | Candidate result |
| --- | --- |
| Desktop, Server, WASM package-only sample builds | Passed |
| Installed desktop protocol harness | 51 checks passed |
| Installed shared/Server harness | 200 checks passed |
| Actual compiled sample success/error handlers | 19 checks passed |
| Isolated Python wheel | 9 tests and dependency check passed |
| Isolated Python source distribution | 9 tests and dependency check passed |
| Installed Server browser sample | 4 groups passed |
| Installed WASM browser sample | 4 groups passed |
| Installed WASM Connect regression | Passed |
| Byte-identical packaged browser bundle security fixture | 11 groups passed |
| Browser signed-token/transport tests | 13 tests passed |

NuGet (including transitive dependencies), Python's resolved runtime dependencies, and bundled browser runtime dependencies reported no known vulnerabilities in the candidate audit. Package/source inspection and dependency/license inventory passed. Fresh package builds and consumer builds completed without warnings or errors. These are point-in-time results for the checked artifacts.

Run the existing checks described in `validation.md`. To repeat the sample error checks on Windows:

```powershell
./scripts/check-sample-errors.ps1 -PackageDirectory $CandidatePackages -Version 0.1.0-rc.1
```

The release evidence includes package/source inspection, dependency advisory results, resolved dependency/license metadata, and SHA-256 hashes. Advisory results are point-in-time checks, not a guarantee that vulnerabilities do not exist. Local recovery files, live test identities, token values, and production deployment artifacts are excluded from source distribution.

## Remaining release gates

This candidate is for XTR evaluation. Public publication still requires the release owner's approval, package-feed ownership, final source/tag review, and the chosen public release version. Rebuild and revalidate if source or dependencies change. SDK builds and validation do not deploy providers or publish packages.

Before a later dual-provider release, complete the separately approved MCS schema/backend/issuer rollout, registrations and grants, browser-origin configuration, and four-platform live acceptance. Preserve legacy clients and existing access during that rollout.

Blazor Server's default store is single-instance and in-memory. Multi-instance production consumers must supply shared session storage, atomic refresh coordination, and shared Data Protection keys. Desktop support in this release is Windows-first; other platforms have not been accepted.
