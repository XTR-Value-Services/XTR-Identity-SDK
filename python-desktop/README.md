# Python desktop SDK

**Published prerelease:** [xtr-identity 0.1.0rc6](https://pypi.org/project/xtr-identity/0.1.0rc6/). Select MCS or XTR at startup. MCS combined-consent services and live two-API acceptance are verified; XTR remains Authentication-only. RC6 includes the authorization-code exchange compatibility fix for OpenIddict. See [provider selection and sample setup](../docs/dual-provider.md).

Windows-first Python 3.11+ OIDC client for MCS and XTR. Uses the system browser,
authorization code + S256 PKCE, and a temporary HTTP listener on `127.0.0.1`.
Authlib and its JOSE dependency joserfc validate signed ID tokens; Requests provides HTTPS transport. The browser,
callback listener, randomness, hashing, and threading use Python's standard library.
No XTR.Authentication dependency, client secret, or private provider code is included.

## Install

Install from PyPI: `python -m pip install xtr-identity==0.1.0rc6`.
From this source folder: `python -m pip install .` (or `-e .` for development).
For a local wheel: `python -m pip install ../artifacts/releases/0.1.0-rc.6/packages/xtr_identity-0.1.0rc6-py3-none-any.whl`.
The explicit version selects the published RC6 prerelease. PyPI provides both a wheel and a source distribution.

```python
from xtr_identity import IdentityClient, Options, Provider

with IdentityClient(Options(Provider.XTR, "your-approved-public-client-id")) as client:
    session = client.login()
    print(session.claims.get("name", "Customer"))
    print(client.me())
    organizations = client.organizations()
    # client.organization(organizations["items"][0]["organizationId"])
    client.disconnect()  # Explicit remote revocation.
```

Select `Provider.MCS` or `Provider.XTR` once at startup. Independent client objects
provide independent connections. Optional `authority` and `api_base_address` must
be absolute HTTPS URLs ending in `/`; use them for approved test environments.
A connection may request multiple configured resources in one browser consent.
The issuer and backend must support combined consent before using this option.
Access tokens remain restricted to one API; the SDK shares and serializes one
rotating refresh credential for the connection. Additional resources require
approved `offline_access`; they never trigger an independent browser login.
The SDK remembers each API token's granted scopes independently. A narrower
grant remains the upper bound for later token requests and responses for that
API, including after token expiry or a temporary resource denial. In a combined
connection, `Session.scopes` describes the consent envelope while
`Session.access_scopes` describes the current primary API token's effective grant.

```python
from xtr_identity import ResourceOptions

options = Options(
    Provider.MCS, "your-approved-public-client-id",
    additional_resources=(ResourceOptions(
        "urn:xtr:valuation-api", "https://moorecostestimator.com/",
        ("valuation.plugins.read", "valuation.models.read")),),
)
with IdentityClient(options) as connection:
    connection.login()  # One combined consent for both resources.
    print(connection.me())
    organization = connection.organizations()["items"][0]["organizationId"]
    valuation = connection.for_resource("urn:xtr:valuation-api")
    with valuation.request("GET", "api/Plugins/Names", organization_id=organization) as response:
        response.raise_for_status()
        print(response.json())
    connection.disconnect()  # Revokes the whole connection, including both resources.
```

`get_access_token(resource=...)` and `request(..., resource=...)` accept only resources
configured at startup. `for_resource(resource)` supplies a fixed-resource HTTP view;
it does not own a separate session. Directory helpers select the Authentication API
even when another configured resource is primary. Valuation production is MCS-only.
Tokens are never sent to other origins or through HTTP redirects.

Register a **native/public** client with an IP-loopback callback
`http://127.0.0.1/callback` (or a registered explicit port) and native-client port
variation enabled by the provider. The SDK binds an available port before opening
the browser. Registration, scopes, organization grants, and customer permissions
are administered by the provider; installing a package cannot create them.
The refresh/native-client provider update must be deployed before this flow works
against an older HTTPS-only, no-refresh registration.
The provider registration uses `ApplicationType="native"`, `AllowRefreshTokens=true`,
and an approved `offline_access` scope for the default renewable session.

## Sessions and API methods

`login(timeout=300, cancel=threading.Event(), force_consent=False)` is blocking: call it on a worker
thread in desktop apps. `get_access_token()` refreshes when the token has less than
30 seconds remaining. `refresh()` forces a refresh. Requests sharing the client
serialize renewal and replace the rotated token atomically. A connection ends
no later than 24 hours after login and honors a shorter provider
`connection_expires_at`. Network failures during refresh clear the session because
the server may already have consumed the old token; sign in again instead of retrying it.

`login()` starts a new browser authorization flow; reuse the existing client/session
and its API methods for ordinary operations. An issuer with consent reuse enabled
may reuse an unchanged, still-valid connection during a later browser login. This
preserves the original connection expiry; it does not start another 24 hours.
Use `login(force_consent=True)` only when the user explicitly wants to review or
change approved organizations/permissions. Expired or revoked consent cannot be reused.

Tokens remain in memory and disappear on process exit. `sign_out()` clears local
tokens. `disconnect()` revokes the connection remotely and clears local tokens;
if revocation fails, the exception reports that remote revocation was not confirmed.
Neither method signs the user out of the provider's browser session.

The typed dictionary helpers are `me()`, `organizations()`, `organization(id)`,
`access(id)`, `applications(id)`, `entitlements(id)`, `users(id, offset=0, limit=50)`,
and `groups(id, offset=0, limit=50)`. Additional endpoints require their approved
scopes; the defaults request only profile and organization reads. Selection is
explicit: pass a nonempty organization ID for organization-bound methods. The wire
header remains `MCS-Organization-Id` for MCS and XTR.
`request(method, relative_path, organization_id=...)` supports other approved resource
operations; close the returned Requests response. It does not retry writes.

`AuthenticationError.code` distinguishes cancellation, timeout, login-required,
invalid identity/response, transport, and remote failure. Avoid logging authorization
URLs, callback query strings, raw tokens, or the Requests response body.

## Example and checks

Set `XTR_IDENTITY_CLIENT_ID`, optionally `XTR_IDENTITY_PROVIDER=XTR`, then run
`python examples/tkinter_app.py`. Tkinter is included with the standard Windows
Python installer. The example keeps network work off the UI thread.

```powershell
python -m pip install -e . build
python -m unittest discover -s tests -v
python -m build
```

Tests use generated signing keys, fake provider HTTP transport, and real local
loopback callbacks; they do not log into production. Package installation and live
provider consent require separate verification. Source is MIT licensed.
