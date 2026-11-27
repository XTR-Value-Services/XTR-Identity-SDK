# XTR.Identity RC6 validation

Current versions: NuGet **0.1.0-rc.6**, Python **0.1.0rc6**. See [release scope, live evidence, limitations, and installation](release-candidate.md). The [successful publishing run](https://github.com/XTR-Value-Services/XTR-Identity-SDK/actions/runs/45956173004) identifies the public release build and its validation artifacts. Local preparation-bundle reports describe their own artifacts; their hashes are not claimed to identify the registry uploads.

## Automated coverage

Clean package-only consumers cover .NET desktop, Server, and WASM; installed desktop (67 checks) and shared/Server (291 checks) protocol harnesses validate actual NuGet assemblies. The 26 compiled sample-handler checks cover success, authorization/transport errors, pagination, resource-bound token selection, and XTR's Authentication-only configuration. Separate virtual environments install and test the Python wheel and source distribution (19 tests each). Source builds also exercise the renamed APIs and namespaces. All .NET sample/consumer builds passed with zero warnings/errors.

Browser fixtures cover signed identity validation, state/nonce/PKCE, key rotation, expiry, concurrency, lost refresh responses, destination restrictions, reload, duplicate tabs, and common disconnect across resources. Installed browser samples check packaged pages/assets, anonymous errors, reload, and one authorization start with one resource for XTR or two for MCS. Production requests are blocked or mocked in these automated browser checks. The packaged browser bundle is checked against the bytes used by the security fixtures.

RC6 runs 13 browser unit tests, 12 security scenario groups per provider, 7 combined-resource groups, 4 installed Server groups, 4 installed WASM groups, and 2 compiled provider-selection groups. These are controlled automated checks, not a new production sign-in. Publication subsequently succeeded for all four NuGet packages and both Python distributions. Registry metadata confirmed RC6 availability; this is distinct from a new public-feed clean-consumer installation or live provider acceptance.

## Repeat source checks

Run from the SDK source root on Windows with .NET 10, Node.js/npm, and Python 3.11+:

```powershell
dotnet run --project tests/XTR.Identity.Checks
dotnet run --project dotnet-desktop/tests/XTR.Identity.Desktop.Checks
python -m pip install ./python-desktop
python -m unittest discover -s python-desktop/tests -v
Push-Location dotnet-blazor-webassembly
npm ci
npm run build
npm test
node tests/browser-checks.mjs
node tests/combined-browser-checks.mjs
Pop-Location
```

Use `XTR_IDENTITY_PROVIDER=MCS` or `XTR` for the existing browser fixture's provider presets; combined Authentication/Valuation acceptance targets MCS. The Playwright fixtures use Edge on Windows by default. Source fixture passes do not replace fresh installed-package validation.

For actual sample error handlers against a candidate feed:

```powershell
./scripts/check-sample-errors.ps1 -PackageDirectory $CandidatePackages -Version 0.1.0-rc.6
```

## Distribution checks

Build NuGet packages with `./scripts/build.ps1`. Build Python using `python -m build python-desktop --outdir artifacts/packages` after installing the build tooling. Inspect packages with `python scripts/check-packages.py`. Install all platforms from the candidate feed into new consumers using a fresh NuGet cache, and install wheel/source distributions independently in new Python virtual environments.

`./scripts/validate-release.ps1` performs the repeatable source/browser checks, builds the distributions, runs `scripts/check-clean-consumers.py` against the real samples and protocol harnesses, checks installed sample handlers, and separately installs/tests the Python wheel and source archive. It uses Edge on Windows. The additional installed-sample browser checks in the RC6 report were run against isolated local hosts. Publishing remains opt-in in GitHub Actions.

Before releasing, check resolved NuGet, Python, and browser runtime dependencies against current advisories; inspect package/source contents for credentials, private deployment artifacts, and prohibited dependencies; record license metadata and SHA-256 hashes. No package may depend on XTR.Authentication or private provider projects. The public source archive excludes build caches, local diagnostics, deployment evidence, and the separate customer-specific acceptance harness; general Tkinter, WinForms, Server, and WASM examples remain included.

## Live acceptance boundaries

MCS combined consent and two-API reads passed on all four platforms. Server and WASM passed natural-expiry renewal on the same connection without extending the 24-hour cutoff; WASM also passed reload and duplicate-tab isolation. XTR remains Authentication-only and its documented live flows passed. These live records belong to preceding combined candidates; RC6 preparation runs local automated checks without new production sign-ins or deployments.

MCS revocation retests remain explicitly waived using prior XTR acceptance. A full elapsed 24-hour live test and live optional-directory scopes are not claimed. SQL-backed provider checks previously covered combined consent, transaction/concurrency behavior, atomic redemption/replay, and durable recovery; RC6 SDK preparation does not rerun or deploy provider systems. A final non-destructive combined-connection portal display spot check remains recommended before publication.
