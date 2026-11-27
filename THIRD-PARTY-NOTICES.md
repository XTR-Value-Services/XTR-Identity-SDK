# Third-party dependencies

The SDK source is MIT licensed. Dependencies retain their own licenses:

- .NET / ASP.NET Core and Microsoft IdentityModel: MIT.
- The WASM SDK uses Microsoft's public .NET authentication interfaces plus bundled oidc-client-ts (Apache-2.0), jose (MIT), and jwt-decode (MIT). Complete upstream notices accompany the static assets. It does not load Microsoft's older bundled JavaScript.
- Python Authlib and joserfc: BSD-3-Clause; Requests: Apache-2.0. Their cryptography and HTTP dependencies retain their respective licenses.

Package manifests declare runtime dependencies; framework references use the consumer's supported .NET 10 runtime. Build/test tools are not redistributed as SDK runtime code. Inspect resolved package metadata and bundled notices before publication. No private application source, certificates, customer registration files, or deployment secrets are included in distribution files.
