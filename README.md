# XTR Identity SDKs

Add sign-in, organization selection, and authenticated API access to Python and .NET applications using **MCS** or **XTR**. Select one provider at application startup. MCS supports Authentication and Valuation through one connection; XTR supports Authentication only.

| Platform | Quickstart | Package |
| --- | --- | --- |
| Python desktop | [Python desktop](python-desktop/README.md) | [xtr-identity](https://pypi.org/project/xtr-identity/0.1.0rc7/) |
| .NET 10 desktop | [.NET desktop](dotnet-desktop/README.md) | [XTR.Identity.Desktop](https://www.nuget.org/packages/XTR.Identity.Desktop/0.1.0-rc.7) |
| .NET 10 Blazor Server | [Blazor Server](dotnet-blazor-server/README.md) | [XTR.Identity.BlazorServer](https://www.nuget.org/packages/XTR.Identity.BlazorServer/0.1.0-rc.7) |
| .NET 10 Blazor WebAssembly | [WebAssembly](dotnet-blazor-webassembly/README.md) | [XTR.Identity.BlazorWebAssembly](https://www.nuget.org/packages/XTR.Identity.BlazorWebAssembly/0.1.0-rc.7) |

The .NET platform packages include [XTR.Identity.Core](https://www.nuget.org/packages/XTR.Identity.Core/0.1.0-rc.7) as a dependency. Python requires 3.11+; the .NET packages target .NET 10. Desktop examples target Windows.

## Install

RC7 is a documentation-only prerelease. Choose the command for your application; run a .NET command in its project directory.

```powershell
dotnet add package XTR.Identity.Desktop --version 0.1.0-rc.7
dotnet add package XTR.Identity.BlazorServer --version 0.1.0-rc.7
dotnet add package XTR.Identity.BlazorWebAssembly --version 0.1.0-rc.7
python -m pip install xtr-identity==0.1.0rc7
```

Use the explicit version to select this prerelease. See [release notes](docs/release-notes.md) for supported features and limitations, or the [migration guide](docs/xtr-identity-migration.md) if you used the earlier package names.

## Before connecting

Obtain a public client ID, approved callbacks, resource permissions, scopes, and organization grants from your provider administrator. See [application registration](docs/application-registration.md) for the information to supply. Package installation does not provision access.

Configure the provider and client ID at startup, then follow your platform's quickstart. The [provider guide](docs/dual-provider.md) includes endpoint presets and sample startup commands. Native apps use the system browser and IP-loopback callbacks; web apps require registered HTTPS callbacks. WebAssembly also requires approved browser origins for each API it calls.

Defaults request `openid profile offline_access auth.profile.read auth.organizations.read` for `urn:xtr:authentication-api`. Both providers use that resource identifier and the `MCS-Organization-Id` header. No client secret belongs in these public-client applications.

## Connection behavior

- Access tokens expire after five minutes. Rotating refresh tokens renew access within the connection's fixed 24-hour maximum lifetime.
- Desktop tokens stay in memory; Server tokens stay in its session store; WebAssembly uses per-tab session storage and Web Locks.
- A rejected or uncertain refresh requires a new sign-in. Ordinary API permission errors do not trigger refresh or automatic replay of writes.
- Local sign-out clears the application's session. Disconnect requests remote revocation and reports failures. Neither signs the user out of the provider's browser session.
- Organization-bound API calls require an explicit organization ID. Current permissions and organization access determine which calls are authorized.
- One MCS connection can cover multiple configured resources with combined consent. Each API receives its own resource-specific access token. See [combined .NET connections](docs/combined-consent-dotnet.md) and the [Python example](python-desktop/README.md).
- Authentication API helpers and destination-restricted HTTP access are included. A typed Valuation client is not included.

## Source and examples

The repository includes Tkinter, WinForms, Blazor Server, and standalone WebAssembly examples. Each requires your own approved client ID. For .NET source consumption, reference the SDK project; for Python, run `python -m pip install ./python-desktop` from the repository root.

See [building and testing from source](docs/build-and-test.md) for local build commands and synthetic protocol tests.

Source is MIT licensed. See [LICENSE](LICENSE) and [third-party dependencies](THIRD-PARTY-NOTICES.md).
