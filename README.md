# XTR Identity SDKs

Public source and installable SDKs for third-party OIDC connections to **MCS** or **XTR**.
Select one provider at application startup. No package depends on `XTR.Authentication`.

RC6 renames the public packages and APIs to **XTR.Identity**. Existing prerelease consumers should follow the [migration guide](docs/xtr-identity-migration.md). MCS combined-consent and XTR Authentication-only behavior are unchanged.

| Platform | Source and quickstart | Package |
| --- | --- | --- |
| Python desktop | [python-desktop](python-desktop/README.md) | Python wheel / source distribution |
| .NET 10 desktop | [dotnet-desktop](dotnet-desktop/README.md) | `XTR.Identity.Desktop` |
| .NET 10 Blazor Server | [dotnet-blazor-server](dotnet-blazor-server/README.md) | `XTR.Identity.BlazorServer` |
| .NET 10 Blazor WebAssembly | [dotnet-blazor-webassembly](dotnet-blazor-webassembly/README.md) | `XTR.Identity.BlazorWebAssembly` |

The .NET SDKs use `XTR.Identity.Core` for public API contracts and authenticated HTTP access. Source consumers use project references; package consumers install their platform package and its transitive core dependency. Version 0.1.0-rc.6 supports MCS combined consent and XTR Authentication-only, selected at startup. All four SDKs passed live MCS sign-in, profile/organization reads, and renewal on November 24, 2026; see the scoped acceptance results in [dual-provider validation](docs/dual-provider-validation.md). Package feeds are not published by this repository's build.

The combined-consent local candidates are NuGet `0.1.0-rc.6` and Python `0.1.0rc6`. See [combined .NET setup](docs/combined-consent-dotnet.md), [combined Python setup](python-desktop/README.md). The required provider rollout and combined-consent live acceptance are complete for the documented flows. RC6 packages receive fresh automated validation; live evidence was collected on the preceding combined candidates.

See [dual-provider setup](docs/dual-provider.md) for current configuration and sample instructions. The [release candidate guide](docs/release-candidate.md) documents current installation, acceptance, and publication gates. Nothing has been publicly published.

## Before connecting

Obtain an approved public client ID, callback registration, requested scopes, refresh approval, and customer organization grants from MCS/XTR. The SDK cannot create provider registrations or approve access. Defaults request `openid profile offline_access auth.profile.read auth.organizations.read` for `urn:xtr:authentication-api`. Both brands use that resource name and `MCS-Organization-Id` header.

Native registrations use IP-loopback callbacks and the system browser. Browser registrations use exact HTTPS callbacks and approved CORS origins. No client secret belongs in a desktop or browser application.

Provider changes accompanying this release must be deployed before refresh, native production callbacks, and direct browser requests are available. See [provider rollout](docs/provider-rollout.md). XTR provider rollout and live SDK acceptance are complete for the tested flows. MCS provider rollout and core live SDK acceptance are also complete for the documented flows. Revocation retests were intentionally skipped using accepted XTR coverage; local logout was not rerun on MCS.

## Behavior

- Five-minute access tokens; rotating refresh tokens stop at the original 24-hour connection expiry.
- A rejected or uncertain refresh requires a new interactive connection. An explicit pre-redemption `invalid_target` preserves access to unaffected APIs. SDKs never silently replay application writes.
- Desktop tokens are memory-only. Server tokens remain server-side. WASM tokens are held in per-tab session storage.
- Local sign-out clears the app's session. Disconnect additionally revokes the remote connection; failure is reported.
- Profile/organization helpers and optional scoped directory/access/application/entitlement reads are included. Product-specific clients, such as Valuation calculation wrappers, are not.
- One application connection can cover multiple startup-configured resources with combined consent. Each access token targets one API; the SDK selects the matching token and configured destination. Identity and organization helpers use the configured Authentication API.

## Build and distribution

For the combined candidate, run `dotnet pack XTR.Identity.slnx -c Release -p:PackageVersion=0.1.0-rc.6 -o artifacts/releases/0.1.0-rc.6/packages`. Run the verification commands in [validation](docs/validation.md). Install from the local candidate feed, for example:

```powershell
dotnet nuget add source C:/Repos/XTR-Identity-SDK/artifacts/releases/0.1.0-rc.6/packages --name XtrIdentityRC6
dotnet add package XTR.Identity.BlazorServer --version 0.1.0-rc.6
```

Python build and local installation commands are in its quickstart. Feed publication, registry ownership, production registrations, and live customer sign-in are separate release actions.

Source is MIT licensed. See [LICENSE](LICENSE) and [third-party dependencies](THIRD-PARTY-NOTICES.md).

Maintainers: see [publishing setup](docs/publishing.md) for GitHub Actions validation and opt-in NuGet/PyPI Trusted Publishing.
