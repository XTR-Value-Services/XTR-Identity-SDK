# Using either MCS or XTR

Select a provider at startup with RC8 (NuGet `0.1.0-rc.8` or Python `0.1.0rc8`). Use credentials issued by that provider and confirm the target organization in the same environment.

| Setting | MCS | XTR |
| --- | --- | --- |
| .NET provider | `IdentityProvider.MCS` | `IdentityProvider.XTR` |
| Python provider | `Provider.MCS` | `Provider.XTR` |
| Authority | `https://mcsaccount.azurewebsites.net/` | `https://xtraccountserver-bah0h5bqfbb5cje8.centralus-01.azurewebsites.net/` |
| API base | `https://mooreauthenticationapi.azurewebsites.net/` | `https://authenticationapi20260323130653-cvdjgqh9ffdqcpaz.centralus-01.azurewebsites.net/` |

## Managed workloads

For [workload API keys](workload-api-keys.md), use the provider's API base and supply the target organization ID with each request. Both providers use `MCS-Organization-Id`. No authority, client ID or scopes are needed. An active grant requires an eligible application permission. XTR had no eligible application during RC8 testing.

## Interactive applications

Both brands use resource `urn:xtr:authentication-api`, header `MCS-Organization-Id`, and default scopes `openid profile offline_access auth.profile.read auth.organizations.read`. These protocol identifiers are intentional; do not rename them for MCS. Use the selected provider's own assigned public client ID and approved organization grants. Do not assume identity, organization, grant, or connection IDs carry across providers.

The platform quickstarts show XTR; substitute the MCS enum and its assigned client ID to use MCS. Explicit HTTPS authority/API overrides remain available for approved test environments. Configuration must come from trusted startup settings, never request query parameters. To change providers, clear the local connection and restart/reload with the new configuration; no tokens or consent are transferred. Server restarts affect all default in-memory sessions. Both brand registrations must approve the exact callback/origin if the same local host is reused.

## Sample startup

Run commands from the repository root after installing the SDK dependencies. Obtain your own approved client ID and organization access for the selected provider. Sample configuration values are placeholders, not credentials assigned to your application. See [application registration](application-registration.md).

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

Desktop and Server also have XTR/MCS launch profiles. Replace the client ID in the chosen profile with your assigned client ID before using it. Native callbacks are `http://127.0.0.1/callback` with variable-port support; Server uses `https://localhost:7444/customer-auth/callback`.

For standalone WebAssembly, set the approved client ID in `dotnet-blazor-webassembly/examples/WasmSample/wwwroot/appsettings.MCS.json`, then:

```powershell
dotnet run --project dotnet-blazor-webassembly/examples/WasmSample --launch-profile MCS
```

For XTR, set your client ID in `appsettings.XTR.json` and use `--launch-profile XTR`. The WASM dev server selects the matching environment configuration. Its callback is `https://localhost:7443/authentication/login-callback`; its approved origin is `https://localhost:7443`. Public WASM configuration contains no secrets. OS environment variables alone do not configure a browser: for published hosting, put the chosen provider/client ID in the served `appsettings.json` or arrange the matching Blazor environment file. A launch profile only controls local execution. Start a separate connection after switching providers.

## Additional resources

For MCS Authentication and Valuation in one connection, see [combined .NET setup](combined-consent-dotnet.md) or the [Python quickstart](../python-desktop/README.md). XTR supports Authentication only.

For local builds and synthetic tests, see [building and testing](build-and-test.md).
