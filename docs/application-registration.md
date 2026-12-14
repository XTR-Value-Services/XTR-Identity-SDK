# Register an interactive application

For a service or scheduled job, follow [workload API key setup](workload-api-keys.md). The registration steps below apply to applications that sign in users.

Ask your MCS or XTR administrator to register your application and approve access for the organizations it will use. The SDK requires a public client ID and approved settings. Administrators manage registrations and grants separately.

## Information to provide

| Setting | What to provide |
| --- | --- |
| Provider | MCS or XTR; choose one per application connection |
| Application name | The name users should recognize when reviewing consent |
| Client type | Public native for Python/.NET desktop, public web for Blazor Server/WebAssembly |
| Callback URLs | The exact addresses used by your application, as described below |
| Resources | Authentication; optionally Valuation for MCS |
| Scopes | The permissions your application needs for each resource |
| Refresh access | Approval to renew access within the connection's 24-hour maximum |
| Browser origins | Exact HTTPS origins for standalone WebAssembly |
| Organizations | Organizations whose administrators approve your application's requested permissions |

Use the assigned client ID in trusted startup configuration. Do not put a client secret in a desktop or browser application.

## Callback URLs

| Platform | Callback example |
| --- | --- |
| Python or .NET desktop | `http://127.0.0.1/callback` |
| Blazor Server | `https://your-app.example/customer-auth/callback` |
| Blazor WebAssembly | `https://your-app.example/authentication/login-callback` |

Native registrations must allow a variable port on the registered loopback IP address and path. The SDK binds an available port before opening the browser and uses S256 PKCE. HTTP loopback callbacks are for native clients; web callbacks use HTTPS.

For subpath hosting, include the application path in the registered web callback and configure the matching base path in the host. Local examples use `https://localhost:7444/customer-auth/callback` for Server and `https://localhost:7443/authentication/login-callback` for WebAssembly.

## Resources and scopes

The default Authentication resource is `urn:xtr:authentication-api` for both providers. Default scopes are:

```text
openid
profile
offline_access
auth.profile.read
auth.organizations.read
```

Request refresh approval as well as `offline_access`; asking for that scope alone does not grant renewable access. Optional directory endpoints need their corresponding approved scopes. Request only the permissions your application uses.

For MCS Valuation access, also request `urn:xtr:valuation-api` and the scopes required by the Valuation endpoints you call. The read-only samples request `valuation.plugins.read` and `valuation.models.read`. Configure each resource's API base address and scopes at startup. XTR connections support Authentication only.

Approved client permissions define what an application may request. The user still consents to the requested permissions and organizations. Organization membership and the applicable grant must permit the operation being performed.

## Browser origins

For WebAssembly, supply exact origins such as `https://your-app.example` or `https://localhost:7443`, including a nondefault port when used and excluding paths. Each called API must allow that origin and the required request headers, including `Authorization` and `MCS-Organization-Id`. Ask your provider administrator to confirm browser access for all requested resources.

Desktop and Blazor Server API calls run outside the browser and do not require API CORS approval. Web applications still require registered callbacks.

## Verify your configuration

Confirm that the selected provider, assigned client ID, callback, resources, and scopes match the registration. After sign-in, read the profile and list available organizations, then explicitly select an organization for organization-bound requests. Reconnect after changing permissions when new consent is required.

For callback or browser-origin failures, compare the actual address with the registered value. For authorization failures, check the requested scope, selected organization, and approved grant. Never send tokens, callback query strings, or authorization URLs in support requests.
