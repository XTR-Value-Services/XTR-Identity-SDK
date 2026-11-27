# Moving to XTR.Identity

RC6 is the first published prerelease under the XTR.Identity name: NuGet `0.1.0-rc.6` and Python `0.1.0rc6`. This is a prerelease source/API rename, not a compatible upgrade of the earlier Customer.Authentication candidates. No compatibility shim or dependency on the private XTR.Authentication library is included.

## Package and source names

| Previous name | New name |
| --- | --- |
| Customer.Authentication.Core | XTR.Identity.Core |
| Customer.Authentication.Desktop | XTR.Identity.Desktop |
| Customer.Authentication.BlazorServer | XTR.Identity.BlazorServer |
| Customer.Authentication.BlazorWebAssembly | XTR.Identity.BlazorWebAssembly |
| customer-authentication-desktop (PyPI) | xtr-identity |
| customer_authentication (Python import) | xtr_identity |
| Customer-Authentication-SDK (repository) | XTR-Identity-SDK |

Repository: https://github.com/XTR-Value-Services/XTR-Identity-SDK

## Update applications

Remove the previous platform PackageReference and install its XTR.Identity replacement. Update `using Customer.Authentication...` to `using XTR.Identity...`. Source projects and the solution are renamed accordingly (`XTR.Identity.slnx`). Rebuild custom session stores and consumers against the renamed contracts.

| Previous API/configuration | New API/configuration |
| --- | --- |
| CustomerAuthenticationOptions | XtrIdentityOptions |
| CustomerAuthenticationException | XtrIdentityException |
| AddCustomerAuthentication / AddCustomerWebAssemblyAuthentication | AddXtrIdentity |
| MapCustomerAuthentication | MapXtrIdentity |
| CustomerProvider / CustomerResourceOptions | IdentityProvider / IdentityResourceOptions |
| CustomerApiClient / CustomerServerConnection | IdentityApiClient / IdentityServerConnection |
| ICustomerTokenProvider / ICustomerResourceTokenProvider | IIdentityTokenProvider / IIdentityResourceTokenProvider |
| CustomerBrowserSession / CustomerBrowserHttpClient | IdentityBrowserSession / IdentityBrowserHttpClient |
| CustomerAccount / CustomerConnectionStatus components | IdentityAccount / IdentityConnectionStatus |
| ICustomerSessionStore / MemoryCustomerSessionStore | IIdentitySessionStore / MemoryIdentitySessionStore |
| CustomerProfile, CustomerOrganization and other response types | IdentityProfile, IdentityOrganization and matching Identity-prefixed types |
| CustomerClient (Python) | IdentityClient |
| CustomerAuthentication configuration section | XtrIdentity |
| CUSTOMER_AUTH_* sample/test environment variables | XTR_IDENTITY_* |

For Python, use `from xtr_identity import IdentityClient, Options, Provider`. Python response types in `xtr_identity.models` also use the Identity prefix. For .NET configuration overrides, use `XtrIdentity__Provider`, `XtrIdentity__ClientId`, and `XtrIdentity__EnableValuation`.

WASM static assets now live under `_content/XTR.Identity.BlazorWebAssembly/`; the bundled script is `xtr-identity.js`. The SDK loads it automatically. Update any custom asset references. Server cookie naming changes with the SDK name; sign in again after updating. Do not run old and new SDK versions together in one application.

## Existing registrations and provider behavior

Callbacks and routes remain `/customer-auth/callback` for Server and `/authentication/login-callback` for WASM. The account routes remain `/customer-auth` and `/customer-account`. Native loopback callbacks, provider endpoints, resource URNs, scopes, organization headers, and business grants are unchanged. Browser serialization/storage keys and internal server scheme/claim identifiers retain their established values for protocol/session consistency. These are compatibility identifiers, not package branding.

MCS still supports one combined Authentication/Valuation connection; XTR still supports Authentication only. No registration or production deployment is required solely for this rename. Historical release records retain their original names and versions; their live acceptance does not constitute a new RC6 live run.

## Publisher settings

Update the GitHub repository name in both registry policies to `XTR-Identity-SDK`. Use NuGet package glob `XTR.Identity.*` and PyPI project `xtr-identity`. Keep owner `XTR-Value-Services`, workflow `publish.yml`, and environments `nuget` / `pypi`. Remove obsolete pending publisher entries when no longer needed. See [publishing](publishing.md). RC6 publication has completed; new maintainers need package ownership or appropriate registry permissions to publish later versions.
