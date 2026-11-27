# Provider rollout

This is a staged deployment checklist, not an automatically executed migration. XTR rollout and the documented live acceptance flows were completed November 24, 2026. MCS combined-consent services and Valuation exact-origin CORS are deployed and verified. XTR remains Authentication-only. RC5 preparation does not redeploy either provider.

The numbered steps below describe deployment prerequisites for a new environment; do not replay completed XTR migrations or registrations.

1. Apply `AuthenticationAPI/Documentation/Database/30_Vendor_Refresh_Clients.sql` to each intended Authentication database. Existing clients default to `AllowRefreshTokens=0`.
2. Deploy AuthenticationAPI broker compatibility: Authorize returns `expiresUtc`; Revalidate returns `{active, expiresUtc}` with null expiry for inactive connections. Refresh-approved `offline_access` connections expire exactly 24 hours after consent; legacy connections retain their configured lifetime.
3. Apply issuer migration `20261122224532_AddVendorRefreshRevocationOutbox` and deploy its native-client, strict refresh rotation, and CORS support. Follow `MCS-Account/Documentation/Authentication/VENDOR_OIDC_SDK_CONNECTIONS.md` and its guarded SQL-generation instructions; startup does not migrate production.
4. Use the audited client update operation to opt in chosen protocol registrations. Review `AuthenticationAPI/Documentation/Database/31_Administer_Vendor_Refresh.sql` to enable the matching business client's `AllowRefreshTokens` flag and approved `offline_access` scope. It requires an exact database, reviewed existing value, authorized actor, reason, and explicit apply flag. Disabling refresh also revokes existing refresh connections permanently. Do not enable all clients implicitly.
5. Register native applications as native, with literal IP-loopback callback paths; register web apps with exact HTTPS callbacks. Configure each approved browser origin on the issuer and `VendorOidc:AllowedBrowserOrigins` on AuthenticationAPI. These must be canonical HTTPS origins without paths or trailing slash. Never add wildcard origins or broker endpoints to browser CORS.
6. Complete fresh consent and SDK smoke tests for MCS and XTR with approved test identities. Existing connections cannot acquire refresh permission retroactively.
7. Verify rotation, the 24-hour bound, revocation/replay, organization isolation, and browser preflights before publishing packages.

API access remains subject to current grants, membership, permissions, and licenses on each request. Broker revalidation preserves the existing eligible-organization semantics; renewal does not enlarge a connection. A revoked and reapproved grant requires new consent.

Revocation retries are durable at the issuer. If the broker is unavailable, protocol renewal stops immediately for a revoked family; already-issued JWT access can last until its five-minute expiry or successful business revocation. Monitor pending outbox deliveries and failures without logging token material.

Rollback: disable new refresh approvals and browser origins first, retain additive schema, and revoke new connections as required. Do not roll an older issuer forward against already-refresh-enabled registrations without explicitly disabling those registrations. Coordinate API/issuer rollback rather than dropping columns or outbox rows.
