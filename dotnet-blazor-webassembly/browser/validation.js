import { createLocalJWKSet, jwtVerify } from "jose";

export async function validateTokens(user, envelope, options, metadata, previous, pending, fetchJson) {
    const now = Math.floor(Date.now() / 1000);
    const expiry = envelope?.connection_expires_at;
    if (!Number.isSafeInteger(expiry) || expiry <= now || expiry > now + 86460 || (previous && expiry > previous.expires)) {
        throw new Error("The server did not return a valid bounded connection expiry.");
    }
    if (!envelope || envelope.token_type?.toLowerCase() !== "bearer" || envelope.access_token !== user.access_token
        || typeof envelope.expires_in !== "number" || envelope.expires_in <= 0 || envelope.expires_in > expiry - now + 30
        || typeof user.refresh_token !== "string" || !user.refresh_token
        || envelope.refresh_token !== user.refresh_token
        || (previous && envelope.refresh_token === previous.refreshToken)) {
        throw new Error("The authentication response did not contain a valid rotated session.");
    }
    if (!user.id_token || envelope.id_token !== user.id_token) {
        throw new Error("A signed ID token is required for each connection response.");
    }
    const scopes = typeof user.scope === "string" ? user.scope.split(" ").filter(Boolean) : [];
    const requested = options.defaultScopes || [];
    if (!scopes.includes("openid") || scopes.length !== new Set(scopes).size
        || scopes.some(scope => !requested.includes(scope) || (previous && !previous.scopes.includes(scope)))) {
        throw new Error("The returned scopes exceed the requested or previously granted access.");
    }
    if (envelope.scope !== undefined) {
        const returned = typeof envelope.scope === "string" ? envelope.scope.split(" ").filter(Boolean) : [];
        if (returned.length !== scopes.length || returned.some(scope => !scopes.includes(scope))) {
            throw new Error("The token response scopes do not match the stored session.");
        }
    }
    const jwks = await fetchJson(metadata.jwks_uri);
    const { payload } = await jwtVerify(user.id_token, createLocalJWKSet(jwks), {
        issuer: options.authority,
        audience: options.client_id,
        algorithms: ["RS256"],
        requiredClaims: ["iss", "sub", "aud", "exp", "iat"],
        clockTolerance: 30
    });
    if (typeof payload.sub !== "string" || !payload.sub || payload.iat > now + 30
        || (payload.azp !== undefined && payload.azp !== options.client_id)
        || (Array.isArray(payload.aud) && payload.aud.length > 1 && payload.azp !== options.client_id)) {
        throw new Error("The ID token identity or authorized party is invalid.");
    }
    const nonce = previous?.nonce || pending?.nonce;
    if (!nonce || (!previous && payload.nonce !== nonce) || (previous && payload.nonce !== undefined && payload.nonce !== nonce)
        || (previous && payload.sub !== previous.subject)) {
        throw new Error("The ID token is not bound to this authentication session.");
    }
    if (payload.at_hash !== undefined) {
        const digest = new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(user.access_token)));
        const hash = btoa(String.fromCharCode(...digest.slice(0, digest.length / 2))).replaceAll("+", "-").replaceAll("/", "_").replaceAll("=", "");
        if (payload.at_hash !== hash) {
            throw new Error("The access token hash does not match its signed ID token.");
        }
    }
    return { expires: expiry, nonce, subject: payload.sub, refreshToken: user.refresh_token, scopes };
}
