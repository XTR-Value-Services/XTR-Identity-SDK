# Build and test from source

For SDK source development, use .NET 10, Python 3.11+, and Node.js/npm. Building the WinForms example and running the complete check suite require Windows. Browser checks use Edge on Windows; the Playwright scripts can use Chromium elsewhere or the `BROWSER_EXECUTABLE` override.

Run the commands below from the repository root unless noted otherwise. Package consumers do not need Node.js; the WebAssembly package includes its browser assets.

## Build

```powershell
dotnet build XTR.Identity.slnx -c Release
python -m pip install -e ./python-desktop
```

To rebuild the WebAssembly browser assets:

```powershell
Push-Location dotnet-blazor-webassembly
npm ci
npm run build
Pop-Location
```

Rebuild the .NET solution after changing those assets.

## Run tests

```powershell
dotnet run --project tests/XTR.Identity.Checks
dotnet run --project dotnet-desktop/tests/XTR.Identity.Desktop.Checks
python -m unittest discover -s python-desktop/tests -v
Push-Location dotnet-blazor-webassembly
npm ci
npm run build
npm test
node tests/browser-checks.mjs
node tests/combined-browser-checks.mjs
Pop-Location
```

The tests use generated signing keys, synthetic identities, local callbacks, and mocked provider responses. They cover token validation, resource selection, refresh rotation, expiry, destination restrictions, API errors, reload, and duplicate-tab isolation. They require no real user credentials. `XTR_IDENTITY_PROVIDER=MCS` or `XTR` selects a provider preset for the browser fixture without signing in to that provider.

## Build local packages

```powershell
./scripts/build.ps1
python -m pip install build
python -m build python-desktop --outdir artifacts/packages
python scripts/check-packages.py
```

The output directory is `artifacts/packages`. Use a clean checkout/output directory when checking distributions so older packages are not mixed with the current build.

To exercise the samples and protocol checks against locally installed NuGet packages, run:

```powershell
python scripts/check-clean-consumers.py
./scripts/check-sample-errors.ps1 -PackageDirectory ./artifacts/packages -Version 0.1.0-rc.8
```

`check-clean-consumers.py` creates isolated consumers and a new NuGet cache under `artifacts/clean-consumers`. For a different source version, use the version declared in `Directory.Build.props` in the sample-error command.

## Validate a release candidate

From a clean checkout on Windows, activate a dedicated Python virtual environment and run `./scripts/validate-release.ps1`. It installs build tools, builds browser assets, runs protocol and browser tests, packs all four NuGet packages and both Python distributions, and tests isolated package installations. Review `artifacts/package-inspection.json` and the six files in `artifacts/packages`. The script does not publish packages.

For interactive testing, obtain a client registration and test account from your provider administrator. For a trusted service, follow [workload API keys](workload-api-keys.md) and verify the workload and target organization returned by `RequestContext`. Live checks are separate from the automated suite. Never put real credentials in test fixtures.
