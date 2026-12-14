# XTR Identity SDKs

Use Python 3.11+ or .NET 10 to authenticate a service with a managed workload key or sign in a user with MCS or XTR. Choose the client that matches who will make the request.

| Use case | Quickstart | Package |
| --- | --- | --- |
| Python service or scheduled job | [WorkloadClient](docs/workload-api-keys.md) | [xtr-identity](https://pypi.org/project/xtr-identity/) |
| .NET service or scheduled job | [WorkloadApiClient](docs/workload-api-keys.md) | [XTR.Identity.Core](https://www.nuget.org/packages/XTR.Identity.Core) |
| Python desktop sign-in | [Python desktop](python-desktop/README.md) | [xtr-identity](https://pypi.org/project/xtr-identity/) |
| .NET desktop sign-in | [.NET desktop](dotnet-desktop/README.md) | [XTR.Identity.Desktop](https://www.nuget.org/packages/XTR.Identity.Desktop) |
| Server-hosted sign-in | [Blazor Server](dotnet-blazor-server/README.md) | [XTR.Identity.BlazorServer](https://www.nuget.org/packages/XTR.Identity.BlazorServer) |
| Browser sign-in | [Blazor WebAssembly](dotnet-blazor-webassembly/README.md) | [XTR.Identity.BlazorWebAssembly](https://www.nuget.org/packages/XTR.Identity.BlazorWebAssembly) |

## Install RC8

Choose one command for your application. Run .NET commands in the consuming project. The platform packages already include Core as a dependency.

```powershell
python -m pip install xtr-identity==0.1.0rc8
dotnet add package XTR.Identity.Core --version 0.1.0-rc.8
dotnet add package XTR.Identity.Desktop --version 0.1.0-rc.8
dotnet add package XTR.Identity.BlazorServer --version 0.1.0-rc.8
dotnet add package XTR.Identity.BlazorWebAssembly --version 0.1.0-rc.8
```

The explicit versions select the prerelease. For local packages, see [building from source](docs/build-and-test.md). See the [release notes](docs/release-notes.md) for supported scenarios and the [migration guide](docs/xtr-identity-migration.md) for earlier package names.

## Authenticate a workload

Use a managed key only in a trusted process. Ask an administrator for the target organization GUID and an active grant with an eligible application permission. Keep keys out of client-side code and distributed desktop applications.

The [Python and .NET workload examples](docs/workload-api-keys.md) read the selected organization's request context without browser sign-in. Listing a user's organizations still requires interactive sign-in.

## Sign in a user

Obtain a public client ID, approved callbacks, resource permissions, scopes, and organization grants from your provider administrator. See [application registration](docs/application-registration.md) for the information to supply. Package installation does not provision access.

Configure the provider and client ID at startup, then follow your platform's quickstart. The [provider guide](docs/dual-provider.md) includes endpoint presets and sample startup commands. Native apps use the system browser and IP-loopback callbacks; web apps require registered HTTPS callbacks. WebAssembly also requires approved browser origins for each API it calls.

Defaults request `openid profile offline_access auth.profile.read auth.organizations.read` for `urn:xtr:authentication-api`. Both providers use that resource identifier and the `MCS-Organization-Id` header. No client secret belongs in these public-client applications.

## Interactive connection behavior

- Access tokens expire after five minutes. Rotating refresh tokens renew access within the connection's fixed 24-hour maximum lifetime.
- Desktop tokens stay in memory; Server tokens stay in its session store; WebAssembly uses per-tab session storage and Web Locks.
- A rejected or uncertain refresh requires a new sign-in. Ordinary API permission errors do not trigger refresh or automatic replay of writes.
- Local sign-out clears the application's session. Disconnect requests remote revocation and reports failures. Neither signs the user out of the provider's browser session.
- Organization-bound API calls require an explicit organization ID. Current permissions and organization access determine which calls are authorized.
- One MCS connection can cover multiple configured resources with combined consent. Each API receives its own resource-specific access token. See [combined .NET connections](docs/combined-consent-dotnet.md) and the [Python example](python-desktop/README.md).
- Authentication API helpers and destination-restricted HTTP access are included. A typed Valuation client is not included.

## Source and examples

The repository includes Tkinter, WinForms, Blazor Server, and standalone WebAssembly examples. The desktop examples target Windows. Each interactive example requires your own approved client ID. For .NET source consumption, reference the SDK project; for Python, run `python -m pip install ./python-desktop` from the repository root.

See [building and testing from source](docs/build-and-test.md) for local build commands and synthetic protocol tests.

Source is MIT licensed. See [LICENSE](LICENSE) and [third-party dependencies](THIRD-PARTY-NOTICES.md).
