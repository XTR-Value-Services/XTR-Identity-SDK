# Standalone Blazor WebAssembly

[XTR.Identity.BlazorWebAssembly 0.1.0-rc.8](https://www.nuget.org/packages/XTR.Identity.BlazorWebAssembly). Select MCS or XTR at startup. MCS supports combined Authentication and Valuation connections. XTR supports Authentication only. See [combined connection setup](https://github.com/XTR-Value-Services/XTR-Identity-SDK/blob/main/docs/combined-consent-dotnet.md) and [provider selection](https://github.com/XTR-Value-Services/XTR-Identity-SDK/blob/main/docs/dual-provider.md).

Workload API keys are unsupported in WebAssembly. Keep keys and `WorkloadApiClient` on a trusted server. Never include a key in `wwwroot` or browser storage. See [workload API keys](https://github.com/XTR-Value-Services/XTR-Identity-SDK/blob/main/docs/workload-api-keys.md).

Install `XTR.Identity.BlazorWebAssembly` for .NET 10, or reference the source project under `src`. No backend host or client secret is required. Your static host must serve `index.html` for client-side routes, including authentication callbacks.

Install from NuGet.org in your application project:

```powershell
dotnet add package XTR.Identity.BlazorWebAssembly --version 0.1.0-rc.8
```

```csharp
using XTR.Identity;
using XTR.Identity.BlazorWebAssembly;

builder.Services.AddXtrIdentity(Options =>
{
    Options.Provider = IdentityProvider.XTR;
    Options.ClientId = builder.Configuration["XtrIdentity:ClientId"]!;
});
```

Add the library's route assembly to the application's existing Router:

```razor
<Router AppAssembly="typeof(App).Assembly"
        AdditionalAssemblies="new[] { typeof(IdentityAccount).Assembly }">
    <Found Context="RouteData">
        <AuthorizeRouteView RouteData="RouteData" />
    </Found>
</Router>
```

Import the SDK namespace in `_Imports.razor`. Add a navigation link to `customer-account`; it provides sign-in, identity/status, organization selection, local logout, and disconnect. The SDK imports its packaged JavaScript automatically; do not add Microsoft's `AuthenticationService.js` script separately.

Register the exact HTTPS callback `https://your-app.example/authentication/login-callback` and ask your provider administrator to approve the application's origin for sign-in and every API it calls. Include your application base path in callback registration and configure the HTML `<base>` accordingly. Defaults request `openid profile offline_access auth.profile.read auth.organizations.read`. Other reads need their separately approved scopes. The account page does not provision clients or organization grants.

Inject `IdentityApiClient` for typed API reads and `IdentityBrowserSession` for the selected organization and sign-out/disconnect. Pass `Session.OrganizationId` explicitly to organization-specific API methods. APIs enforce authorization; browser UI state is not an authorization boundary.

The package uses Microsoft's public Blazor authentication interfaces with bundled **oidc-client-ts** and **jose**. The maintained browser libraries supply code/PKCE/refresh protocol handling and full ID-token signature verification; the older JavaScript bundled with Microsoft's authentication package is not loaded. No CDN or runtime npm installation is needed. Upstream license notices ship alongside the static assets.

Tokens live in per-tab session storage. Web Locks prevent a duplicated tab from using copied rotating refresh tokens; a copied tab must establish its own connection. Reloading the same tab preserves the session. Storage/Web Locks and HTTPS are required. Browser shutdown persistence is not guaranteed. The SDK does not reuse copied refresh credentials across tabs or broadcast tokens. A separately established browser session may reuse recorded provider consent and therefore share its revocation scope.

Nonsecret generation, pending-exchange, and expiry markers live in shared local storage. They reject stale copied sessions after an owner tab closes during renewal, even when the browser releases its Web Lock. These markers contain no tokens or user profile. Each token response must also keep its granted scopes within both the startup request and the previous grant.

Refresh is serialized and stops at the original 24-hour bound. Expired, rejected, or uncertain renewals require interactive reconnect. Local logout clears this tab; disconnect additionally revokes its provider connection and reports failures. Neither action claims to sign out of the provider's own session.

## Sample and build

Set the assigned public client ID in `examples/WasmSample/wwwroot/appsettings.json`; all content in `wwwroot` is public. Run `dotnet run --project examples/WasmSample --launch-profile https` with a trusted development certificate and the corresponding approved callback/origin. The sample launches no browser automatically.

The checked-in browser bundle is included in the NuGet package. To rebuild browser source: `npm ci`, `npm run build`, `npm test` from this directory. Then `dotnet build src/XTR.Identity.BlazorWebAssembly` and `dotnet pack src/XTR.Identity.BlazorWebAssembly -o ../artifacts/packages`. Package installation does not require Node.js.

Run `npm run test:browser` for the protocol browser checks in `tests/browser-checks.mjs`; they use synthetic HTTPS routes and headless Edge on Windows (Playwright Chromium elsewhere, or `BROWSER_EXECUTABLE`). They do not authenticate against production. See [building and testing from source](https://github.com/XTR-Value-Services/XTR-Identity-SDK/blob/main/docs/build-and-test.md) for related commands.

Run `node tests/sample-smoke.mjs https://localhost:7443/` against the running sample to check library routing, packaged assets, anonymous API handling, and route reloads. Provider requests are blocked by this test.

Run `node --use-system-ca tests/sample-connect.mjs https://localhost:7443/` (set `XTR_IDENTITY_PROVIDER=XTR` for the XTR sample) to verify that the compiled Connect button enters the packaged login route and emits an authorization request with S256 PKCE, state, nonce, and the configured callback, resource, and scopes. This test fulfills provider discovery and authorization requests locally; it does not sign in to production. The local development HTTPS certificate must be trusted.

## Combined Authentication and Valuation consent

Use `XtrIdentityOptions.AdditionalResources` to configure each additional API's `Resource`, HTTPS `ApiBaseAddress`, and `Scopes` at startup. One login approves all requested resources and uses one connection with separate API tokens. Request refresh approval and the required resource permissions when registering the application. See [combined .NET setup](https://github.com/XTR-Value-Services/XTR-Identity-SDK/blob/main/docs/combined-consent-dotnet.md) and [application registration](https://github.com/XTR-Value-Services/XTR-Identity-SDK/blob/main/docs/application-registration.md). Valuation access is available through MCS; XTR supports Authentication only.
