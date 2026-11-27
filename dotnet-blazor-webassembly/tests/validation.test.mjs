import test from "node:test";
import assert from "node:assert/strict";
import { generateKeyPair, exportJWK, SignJWT } from "jose";
import { validateTokens } from "../browser/validation.js";

const pair = await generateKeyPair("RS256");
const key = { ...await exportJWK(pair.publicKey), kid: "current", use: "sig", alg: "RS256" };
const options = { authority: "https://identity.example/", client_id: "browser-test", defaultScopes: ["openid", "profile", "offline_access"] };
const metadata = { jwks_uri: "https://identity.example/jwks" };
const now = Math.floor(Date.now() / 1000);
const pending = { nonce: "bound-nonce" };
const fetchJson = async () => ({ keys: [key] });

async function fixture(claims = {}, signingKey = pair.privateKey) {
    const access = "opaque-access-token";
    const digest = new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(access)));
    const hash = Buffer.from(digest.slice(0, 16)).toString("base64url");
    const id = await new SignJWT({ nonce: pending.nonce, at_hash: hash, ...claims })
        .setProtectedHeader({ alg: "RS256", kid: "current" })
        .setIssuer(claims.iss ?? options.authority)
        .setAudience(claims.aud ?? options.client_id)
        .setSubject(claims.sub ?? "subject-one")
        .setIssuedAt(now)
        .setExpirationTime(claims.exp ?? now + 300)
        .sign(signingKey);
    const user = { access_token: access, refresh_token: "refresh-one", id_token: id, scope: options.defaultScopes.join(" ") };
    return { user, envelope: { ...user, expires_in: 300, token_type: "Bearer", connection_expires_at: now + 86400 } };
}

test("accepts signed issuer-bound session with nonce and at_hash", async () => {
    const { user, envelope } = await fixture();
    const session = await validateTokens(user, envelope, options, metadata, null, pending, fetchJson);
    assert.equal(session.subject, "subject-one");
    assert.equal(session.expires, now + 86400);
});

for (const [label, claims] of [
    ["wrong issuer", { iss: "https://attacker.example/" }],
    ["wrong audience", { aud: "different-client" }],
    ["wrong authorized party", { azp: "different-client" }],
    ["ambiguous audience without authorized party", { aud: [options.client_id, "other"] }],
    ["wrong nonce", { nonce: "not-the-request" }],
    ["wrong access token hash", { at_hash: "wrong" }],
    ["expired ID token", { exp: now - 60 }]
]) {
    test(`rejects ${label}`, async () => {
        const { user, envelope } = await fixture(claims);
        await assert.rejects(validateTokens(user, envelope, options, metadata, null, pending, fetchJson));
    });
}

test("rejects signature from an unrelated key", async () => {
    const attacker = await generateKeyPair("RS256");
    const { user, envelope } = await fixture({}, attacker.privateKey);
    await assert.rejects(validateTokens(user, envelope, options, metadata, null, pending, fetchJson));
});

test("requires server expiry and a rotating refresh token", async () => {
    const { user, envelope } = await fixture();
    for (const changed of [{ connection_expires_at: undefined }, { connection_expires_at: now + 90000 }, { refresh_token: undefined }]) {
        await assert.rejects(validateTokens(user, { ...envelope, ...changed }, options, metadata, null, pending, fetchJson));
    }
    const previous = { expires: now + 86400, nonce: pending.nonce, subject: "subject-one", refreshToken: user.refresh_token, scopes: options.defaultScopes };
    await assert.rejects(validateTokens(user, envelope, options, metadata, previous, null, fetchJson));
});

test("refresh cannot extend original connection or change subject", async () => {
    const { user, envelope } = await fixture();
    const previous = { expires: now + 86000, nonce: pending.nonce, subject: "subject-one", refreshToken: "old-refresh", scopes: options.defaultScopes };
    await assert.rejects(validateTokens(user, envelope, options, metadata, previous, null, fetchJson));
    const shorter = { ...envelope, connection_expires_at: now + 85000 };
    const session = await validateTokens(user, shorter, options, metadata, previous, null, fetchJson);
    assert.equal(session.expires, now + 85000);
    await assert.rejects(validateTokens(user, shorter, options, metadata, { ...previous, subject: "other" }, null, fetchJson));
});

test("rejects initial scope expansion and refresh expansion beyond prior grants", async () => {
    const { user, envelope } = await fixture();
    const expanded = { ...user, scope: user.scope + " auth.users.read" };
    await assert.rejects(validateTokens(expanded, { ...envelope, scope: expanded.scope }, options, metadata, null, pending, fetchJson));
    const previous = { expires: envelope.connection_expires_at, nonce: pending.nonce, subject: "subject-one", refreshToken: "old", scopes: ["openid", "offline_access"] };
    await assert.rejects(validateTokens(user, envelope, options, metadata, previous, null, fetchJson));
    const reduced = { ...user, scope: "openid offline_access" };
    const accepted = await validateTokens(reduced, { ...envelope, scope: reduced.scope }, options, metadata, previous, null, fetchJson);
    assert.deepEqual(accepted.scopes, ["openid", "offline_access"]);
});
