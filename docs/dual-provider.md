# Using either MCS or XTR

Published prerelease: NuGet `0.1.0-rc.6`, Python `0.1.0rc6`. The same four SDKs serve either provider, selected once at application startup. No separate MCS packages or private authentication dependencies are required. Existing XTR RC1 artifacts remain unchanged.

| Setting | MCS | XTR |
| --- | --- | --- |
| .NET provider | `IdentityProvider.MCS` | `IdentityProvider.XTR` |
| Python provider | `Provider.MCS` | `Provider.XTR` |
| Authority | `https://mcsaccount.azurewebsites.net/` | `https://xtraccountserver-bah0h5bqfbb5cje8.centralus-01.azurewebsites.net/` |
| API base | `https://mooreauthenticationapi.azurewebsites.net/` | `https://authenticationapi20260323130653-cvdjgqh9ffdqcpaz.centralus-01.azurewebsites.net/` |

Both brands use resource `urn:xtr:authentication-api`, header `MCS-Organization-Id`, and default scopes `openid profile offline_access auth.profile.read auth.organizations.read`. These protocol identifiers are intentional; do not rename them for MCS. Use the selected provider's own assigned public client ID and approved organization grants. Do not assume identity, organization, grant, or connection IDs carry across databases.

The platform quickstarts show XTR; substitute the MCS enum and its assigned client ID to use MCS. Explicit HTTPS authority/API overrides remain available for approved test environments. Configuration must come from trusted startup settings, never request query parameters. To change providers, clear the local connection and restart/reload with the new configuration; no tokens or consent are transferred. Server restarts affect all default in-memory sessions. Both brand registrations must approve the exact callback/origin if the same local host is reused.

## Sample startup

Run commands from the repository root. MCS acceptance registrations now exist, but each integrating application must obtain its own approved client ID and grants. Empty MCS client IDs intentionally fail startup; examples never invent registrations.

Python desktop:

```powershell
$env:XTR_IDENTITY_PROVIDER = 'MCS' # or XTR
$env:XTR_IDENTITY_CLIENT_ID = 'your-approved-public-client-id'
python python-desktop/examples/tkinter_app.py
```

.NET desktop (explicit settings avoid saved launch-profile overrides):

```powershell
$env:XTR_IDENTITY_PROVIDER = 'MCS' # or XTR
$env:XTR_IDENTITY_CLIENT_ID = 'your-approved-public-client-id'
dotnet run --project dotnet-desktop/examples/WinFormsSample --no-launch-profile
```

Blazor Server:

```powershell
$env:XtrIdentity__Provider = 'MCS' # or XTR
$env:XtrIdentity__ClientId = 'your-approved-public-client-id'
dotnet run --project dotnet-blazor-server/examples/ServerSample --no-launch-profile --urls https://localhost:7444
```

Desktop and Server also have XTR/MCS launch profiles. Configure the empty MCS client ID before using `--launch-profile MCS`. Native callbacks are `http://127.0.0.1/callback` with variable-port support; Server uses `https://localhost:7444/customer-auth/callback`.

For standalone WebAssembly, set the approved client ID in `dotnet-blazor-webassembly/examples/WasmSample/wwwroot/appsettings.MCS.json`, then:

```powershell
dotnet run --project dotnet-blazor-webassembly/examples/WasmSample --launch-profile MCS
```

Use `--launch-profile XTR` for the existing XTR configuration. The WASM dev server selects the matching environment configuration. Its callback is `https://localhost:7443/authentication/login-callback`; its approved origin is `https://localhost:7443`. Public WASM configuration contains no secrets. OS environment variables alone do not configure a browser: for published hosting, put the chosen provider/client ID in the served `appsettings.json` or arrange the matching Blazor environment file. A launch profile only controls local execution. Start a separate connection after switching providers.

## Verification and release boundary

The controlled .NET desktop, shared/Server, and Python suites exercise both provider selections. Preset assertions verify actual issuer/API defaults without network calls. The compiled WASM Connect test can override startup configuration locally for each brand using `XTR_IDENTITY_FIXTURE_CONFIG=1` and `XTR_IDENTITY_PROVIDER=MCS` or `XTR`; it intercepts provider traffic. Browser protocol/security tests use a controlled issuer.

Build with `scripts/build.ps1`; Python uses `python -m build python-desktop`. These commands produce local artifacts; published RC6 is available on NuGet.org and PyPI. The historical RC1 XTR live record remains in [release-candidate-rc1.md](release-candidate-rc1.md). MCS schema/API/issuer rollout, Connected Applications enablement, four acceptance registrations, and approved grants are deployed. Live RC2 sign-in, profile/organization reads, and rotating renewal passed on all four platforms; WebAssembly reload and duplicate-tab isolation also passed. See the scoped results in [dual-provider validation](dual-provider-validation.md). Recheck XTR when releasing changed packages. See [the RC6 release guide](release-candidate.md) for public installation and publication evidence; frozen RC2 archives retain their original preparation record.
