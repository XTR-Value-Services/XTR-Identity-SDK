# Workload API keys

Use a managed workload key for a trusted service or scheduled job that acts on behalf of a workload. For an application acting on behalf of a signed-in user, follow [interactive registration](application-registration.md).

## Before you start

1. Ask your provider administrator for an enabled, organization-scoped workload and a managed key. Store the full one-time value (`xtr_wk_<identifier>.<secret>`) in a secret store. Supply the key without the authorization scheme.
2. Confirm the **target organization GUID**. The target can differ from the workload owner. Access to a parent, child or owner organization does not grant access to another organization.
3. Confirm an **active grant** for this workload and target. A grant request and its approval must each include at least one active permission that allows workloads. The target must have a license for the application that provides that permission. Authentication administration permissions are excluded. If no application offers an eligible permission, an administrator cannot activate a grant.

The examples use MCS. Configure the host to inject the key as `XTR_WORKLOAD_API_KEY` and the target GUID as `XTR_ORGANIZATION_ID`. Never put the key in browser code, distributed desktop applications, source control, logs or URLs. Workload clients do not use an OIDC client ID, callback, browser session or refresh token.

## Python 3.11+

Install RC8 with `python -m pip install xtr-identity==0.1.0rc8`.

```python
import os
from xtr_identity import Provider, WorkloadClient

with WorkloadClient(Provider.MCS, os.environ["XTR_WORKLOAD_API_KEY"]) as client:
    with client.request(
        "GET",
        "api/Authentication/RequestContext",
        organization_id=os.environ["XTR_ORGANIZATION_ID"],
    ) as response:
        response.raise_for_status()
        context = response.json()
```

## .NET 10

Install RC8 with `dotnet add package XTR.Identity.Core --version 0.1.0-rc.8`. A service can reuse the client across requests. In Blazor Server, keep the client and key on the server.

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

## Verify the result

The examples call `GET api/Authentication/RequestContext` on the provider's Authentication API. A successful response has `subjectType` set to `Workload`, a `subjectId` matching `workload.workloadId`, and an `organization.organizationId` matching the requested target. Inspect those fields without logging the whole response. A successful read confirms the context for this organization. Each downstream API still checks its own permissions and licensing.

| Result | What to check |
| --- | --- |
| HTTP 401 on `RequestContext` | Confirm the key belongs to the selected provider and is current. Check that the workload is enabled and the key has neither expired nor been revoked. |
| HTTP 403 with no active grant | The provider recognized the key. Check the exact workload and target, grant status and eligibility above. Replacing the key cannot activate a grant. |
| HTTP 401 on `api/Integrations/v1/Organizations`, `Organization` or `Access` | These routes require a signed-in user and approved scopes. Obtain the target ID from an administrator before making a workload request. |
| Redirect | Both clients reject redirects. Check the configured API base and relative path. |

## Providers and destinations

- To use XTR, select `Provider.XTR` or `IdentityProvider.XTR` and supply XTR credentials and a target in XTR. [Provider presets](dual-provider.md) select the Authentication API. During RC8 validation, XTR accepted the workload key but had no eligible application for a grant. An authorized organization read was verified on MCS only.
- Both clients send `Authorization: XTR-Workload <key>` and `MCS-Organization-Id: <target-guid>` on each request. Supply a nonempty GUID and a relative path. The SDK manages the authorization, organization and host headers.
- For another workload-enabled API, create a separate client with an administrator-approved HTTPS base ending in `/`. Set `api_base_address` in Python or `apiBaseAddress` (a `Uri`) in .NET. The key goes directly to that destination. Never take the API base from an incoming request.
- The clients return HTTP errors to the caller without renewing the key or replaying writes. The examples raise on unsuccessful responses. Redirects raise `AuthenticationError` in Python or `XtrIdentityException` in .NET.
- To rotate a key, create a client with the replacement, switch callers, then revoke the previous key through the administrator. Closing a Python client releases local resources only.
