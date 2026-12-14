# XTR.Identity.Core

Use this .NET 10 package for managed workload requests from trusted services. It also supplies the API client, models and token-provider interfaces shared by the interactive XTR Identity SDKs.

```powershell
dotnet add package XTR.Identity.Core --version 0.1.0-rc.8
```

## Authenticate a workload

Ask your administrator for a managed key and an active grant for the target organization. Configure the service host to supply the key from a secret store and the organization GUID through the environment. Never ship the key in browser or desktop client code.

```csharp
using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using XTR.Identity;

string Key = Environment.GetEnvironmentVariable("XTR_WORKLOAD_API_KEY")
    ?? throw new InvalidOperationException("A workload key is required.");
Guid Target = Guid.Parse(Environment.GetEnvironmentVariable("XTR_ORGANIZATION_ID")
    ?? throw new InvalidOperationException("A target organization is required."));

WorkloadApiClient Client = new WorkloadApiClient(IdentityProvider.MCS, Key);
using HttpRequestMessage Request = new HttpRequestMessage(HttpMethod.Get, "api/Authentication/RequestContext");
using HttpResponseMessage Response = await Client.SendAsync(Request, Target);
Response.EnsureSuccessStatusCode();
JsonElement Context = await Response.Content.ReadFromJsonAsync<JsonElement>();
```

This example reads the MCS workload context without browser sign-in. For XTR, use `IdentityProvider.XTR` and the corresponding key and grant. A grant requires an eligible application permission. User profile and directory helpers require interactive sign-in.

See [workload setup and troubleshooting](https://github.com/XTR-Value-Services/XTR-Identity-SDK/blob/main/docs/workload-api-keys.md) and [RC8 release notes](https://github.com/XTR-Value-Services/XTR-Identity-SDK/blob/main/docs/release-notes.md).

## Sign in a user

Choose a [platform package](https://github.com/XTR-Value-Services/XTR-Identity-SDK/blob/main/README.md) for sign-in, renewal and UI. Each platform package already depends on Core. Follow [application registration](https://github.com/XTR-Value-Services/XTR-Identity-SDK/blob/main/docs/application-registration.md) for callbacks, scopes and consent.
