> Historical record: package names and versions below predate XTR.Identity. For current names, see [migration](xtr-identity-migration.md).

> Historical RC2 validation. For combined-consent RC5 and completed live acceptance, see [the current release guide](release-candidate.md).

# Dual-provider preparation validation

Validated November 24, 2026 on Windows. Local versions: .NET `0.1.0-rc.2`, Python `0.1.0rc2`.

| Check | Result |
| --- | --- |
| Full .NET solution, libraries and examples | Passed; zero warnings/errors |
| Shared/Blazor Server protocol and provider preset assertions | 216 passed |
| .NET desktop protocol checks | 51 passed |
| Actual compiled sample error/success handlers | 19 passed |
| Fresh desktop, Server, WASM package-only consumers | All built; zero warnings/errors; RC2 dependencies verified |
| Isolated Python wheel and source installs | 10 tests each; pip check passed; imported installed RC2 confirmed |
| Browser unit tests | 13 passed |
| Browser protocol/security matrix | 11 groups each for MCS and XTR |
| Installed WASM compiled Connect button | 3 assertion groups each for MCS and XTR |
| Package content inspection | Six distributions passed |

The browser matrix intercepts all issuer traffic and uses the selected provider's production endpoint names with synthetic identities/tokens. It covers PKCE, signed identity, concurrent refresh, reload, duplicate-tab protection, ambiguous refresh, signature rejection, revocation failure/success, absolute expiry, local logout, and stale duplicates during owner unload. The Connect checks inject public fixture startup configuration into the actual compiled package consumer; they do not authenticate against production or establish MCS launch-profile/client-registration acceptance.

Both provider presets use the same resource and default scopes. Invalid/unspecified .NET preset selection is rejected. Explicit provider selection is required by the sample startup code; MCS sample profiles contain no assigned client ID yet.

The package inspection checks archive paths, prohibited dependencies, private-key markers, and private artifact extensions. This is a targeted content check, not a guarantee that arbitrary sensitive text can be detected. Third-party dependency versions were not changed; no new advisory audit is claimed here.

XTR live acceptance belongs to the earlier RC1 record. Subsequent MCS production rollout and RC2 live acceptance completed on November 24, 2026: all four installed SDK consumers passed sign-in, profile/organization reads, and renewal after the initial access token expired. Issuer records confirmed one rotated refresh token, unchanged business/protocol authorization, unchanged scope and organization boundaries, and no extension of the original 24-hour cutoff. WebAssembly additionally passed same-tab reload persistence and Brave duplicate-tab isolation. By explicit release-owner decision, MCS revocation retests were skipped using accepted XTR coverage; these are not MCS live passes. Local logout was not rerun on MCS. The elapsed 24-hour cutoff and adverse security cases remain covered by controlled tests, not a 24-hour production soak. Nothing was publicly published. Frozen RC2 artifacts retain their original preparation-only documentation and hashes.

See [dual-provider startup instructions](dual-provider.md). Local packages are under `artifacts/releases/dual-provider-0.1.0-rc.2/packages`; the same folder contains the source archive, validation JSON, and SHA-256 manifest.
