# Blazor Server

[XTR.Identity.BlazorServer 0.1.0-rc.8](https://www.nuget.org/packages/XTR.Identity.BlazorServer). Select MCS or XTR at startup. MCS supports combined Authentication and Valuation connections. XTR supports Authentication only. See [combined connection setup](https://github.com/XTR-Value-Services/XTR-Identity-SDK/blob/main/docs/combined-consent-dotnet.md) and [provider selection](https://github.com/XTR-Value-Services/XTR-Identity-SDK/blob/main/docs/dual-provider.md).

For unattended work, use `WorkloadApiClient` from the included Core package in server-side code. Keep the key separate from user sessions and browser configuration. See [workload API keys](https://github.com/XTR-Value-Services/XTR-Identity-SDK/blob/main/docs/workload-api-keys.md).

Install `XTR.Identity.BlazorServer` from your package feed (or use a project reference to `src/XTR.Identity.BlazorServer`). Target .NET 10.

Install from NuGet.org in your application project:

```powershell
dotnet add package XTR.Identity.BlazorServer --version 0.1.0-rc.8
```

```csharp
using XTR.Identity;
using XTR.Identity.BlazorServer;

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddXtrIdentity(Options =>
{
    Options.Provider = IdentityProvider.XTR;
    Options.ClientId = builder.Configuration["XtrIdentity:ClientId"]!;
});
// After builder.Build(), before mapping application components:
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.MapXtrIdentity();
```

Register the exact HTTPS callback `https://your-app.example/customer-auth/callback` with your provider. Include the application's PathBase if hosted below the origin root. Your registration needs the default scopes, refresh approval, and organization grants. No client secret is used.

The standalone `/customer-auth` page handles login, connection status, organization selection, local logout, and remote revocation. Optionally place `<IdentityConnectionStatus />` in your layout. In interactive components inject `IdentityApiClient` and `IdentityServerConnection`; pass the selected organization explicitly when calling organization-specific helpers. Authentication transitions perform full-page navigation to establish a new circuit.

Tokens stay in the server session store, not cookies or HTML. `IIdentitySessionStore` is an extensibility point: its default is memory-only and single-instance. Multiple replicas require a shared implementation with atomic exclusive refresh leases plus shared ASP.NET Data Protection keys. A restart loses memory sessions and requires sign-in.

A custom store must keep opaque cookie ticket keys separate from immutable `customer_session` connection IDs. `ITicketStore` methods address cookie keys; `RetrieveConnectionAsync`, `RenewConnectionAsync`, and `RemoveConnectionAsync` address immutable connections. A new OIDC callback can renew an existing cookie key: replace its mapping atomically and terminally remove the previous connection. Never let an old circuit ID resolve the replacement account. Connection renewal must preserve its subject and absolute expiry, return `false` after removal, and run under `AcquireAsync`. Cookie replacement/removal must be atomic independently of the connection lease; a late refresh must not restore a replaced or logged-out connection. Sliding cookie renewal is disabled.

The OIDC backchannel pins discovery, signing-key, token, and revocation requests to the configured HTTPS issuer origin and refuses redirects. Authorization destinations are also checked before browser navigation. The API uses a separate transport; changing an API address does not change the issuer trust boundary.

Use this package's named cookie/OIDC schemes deliberately when integrating an app that already has authentication. It preserves existing default schemes; the host must arrange its Blazor principal to use the customer cookie for customer components. Configure trusted forwarded headers and PathBase before authentication middleware. Never accept forwarded hosts from untrusted proxies.

Refresh is serialized per session, rotates credentials, and never extends the original 24-hour connection. An ambiguous renewal clears the session instead of reusing an old refresh token. Local logout does not revoke the provider connection; disconnect revokes it and reports failures. Neither action signs the user out of the provider's own login session.

The sample reads an assigned public client ID from configuration and contains no credentials. Build locally from this folder with `dotnet build src/XTR.Identity.BlazorServer` and pack with `dotnet pack src/XTR.Identity.BlazorServer -o ../artifacts/packages`.

## Combined Authentication and Valuation consent

Use `XtrIdentityOptions.AdditionalResources` to configure each additional API's `Resource`, HTTPS `ApiBaseAddress`, and `Scopes` at startup. One login approves all requested resources and uses one connection with separate API tokens. Request refresh approval and the required resource permissions when registering the application. See [combined .NET setup](https://github.com/XTR-Value-Services/XTR-Identity-SDK/blob/main/docs/combined-consent-dotnet.md) and [application registration](https://github.com/XTR-Value-Services/XTR-Identity-SDK/blob/main/docs/application-registration.md). Valuation access is available through MCS; XTR supports Authentication only.
