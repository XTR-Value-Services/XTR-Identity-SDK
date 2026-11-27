let authority;
let tokenEndpoint;
let tokenResponse;

export function configureTransport(issuer, endpoint) {
    authority = new URL(issuer);
    tokenEndpoint = endpoint;
}

export function takeTokenResponse() {
    const response = tokenResponse;
    tokenResponse = undefined;
    return response;
}

// esbuild injects this scoped fetch into the OIDC dependency; global fetch is untouched.
export async function fetch(input, init = {}) {
    const url = new URL(typeof input === "string" || input instanceof URL ? input : input.url);
    if (!authority || url.protocol !== "https:" || url.origin !== authority.origin || url.username || url.password) {
        throw new Error("The authentication endpoint must belong to the configured HTTPS issuer.");
    }
    const signals = [AbortSignal.timeout(15000)];
    if (init.signal) {
        signals.push(init.signal);
    }
    const response = await globalThis.fetch(input, {
        ...init,
        credentials: "omit",
        redirect: "error",
        cache: "no-store",
        signal: AbortSignal.any(signals)
    });
    if (url.href === tokenEndpoint && (init.method || "GET").toUpperCase() === "POST") {
        tokenResponse = response.ok ? await response.clone().json() : undefined;
    }
    return response;
}
