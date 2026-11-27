# RC5 validation

Current versions: NuGet **0.1.0-rc.5**, Python **0.1.0rc5**. See [release scope, live evidence, limitations, and installation](release-candidate.md). The release bundle's `VALIDATION.json`, reports, and checksums are authoritative for the exact packaged artifacts.

## Automated coverage

Clean package-only consumers cover .NET desktop, Server, and WASM; installed desktop and shared/Server protocol harnesses validate actual NuGet assemblies. The compiled sample-handler checks cover success, authorization/transport errors, pagination, resource-bound token selection, and XTR's Authentication-only configuration. Separate virtual environments install and test the Python wheel and source distribution.

Browser fixtures cover signed identity validation, state/nonce/PKCE, key rotation, expiry, concurrency, lost refresh responses, destination restrictions, reload, duplicate tabs, and common disconnect across resources. Installed browser samples check packaged pages/assets, anonymous errors, reload, and one authorization start with one resource for XTR or two for MCS. Production requests are blocked or mocked in these automated browser checks. The packaged browser bundle is checked against the bytes used by the security fixtures.

## Repeat source checks

Run from the SDK source root on Windows with .NET 10, Node.js/npm, and Python 3.11+:

```powershell
dotnet run --project tests/Customer.Authentication.Checks
dotnet run --project dotnet-desktop/tests/Customer.Authentication.Desktop.Checks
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

Use `CUSTOMER_AUTH_PROVIDER=MCS` or `XTR` for the existing browser fixture's provider presets; combined Authentication/Valuation acceptance targets MCS. The Playwright fixtures use Edge on Windows by default. Source fixture passes do not replace fresh installed-package validation.

For actual sample error handlers against a candidate feed:

```powershell
./scripts/check-sample-errors.ps1 -PackageDirectory $CandidatePackages -Version 0.1.0-rc.5
```

## Distribution checks

Build NuGet packages with `./scripts/build.ps1`. Build Python using `python -m build python-desktop --outdir artifacts/packages` after installing the build tooling. Inspect packages with `python scripts/check-packages.py`. Install all platforms from the candidate feed into new consumers using a fresh NuGet cache, and install wheel/source distributions independently in new Python virtual environments.

Before releasing, check resolved NuGet, Python, and browser runtime dependencies against current advisories; inspect package/source contents for credentials, private deployment artifacts, and prohibited dependencies; record license metadata and SHA-256 hashes. No package may depend on XTR.Authentication or private provider projects. The public source archive excludes build caches, local diagnostics, deployment evidence, and the separate customer-specific acceptance harness; general Tkinter, WinForms, Server, and WASM examples remain included.

## Live acceptance boundaries

MCS combined consent and two-API reads passed on all four platforms. Server and WASM passed natural-expiry renewal on the same connection without extending the 24-hour cutoff; WASM also passed reload and duplicate-tab isolation. XTR remains Authentication-only and its documented live flows passed. These live records belong to preceding combined candidates; RC5 preparation runs local automated checks without new production sign-ins or deployments.

MCS revocation retests remain explicitly waived using prior XTR acceptance. A full elapsed 24-hour live test and live optional-directory scopes are not claimed. SQL-backed provider checks previously covered combined consent, transaction/concurrency behavior, atomic redemption/replay, and durable recovery; RC5 SDK preparation does not rerun or deploy provider systems. A final non-destructive combined-connection portal display spot check remains recommended before publication.
