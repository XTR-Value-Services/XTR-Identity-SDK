/*! Browser dependencies and license terms: THIRD-PARTY-NOTICES.txt. */
import { UserManager, WebStorageStateStore, Log } from "oidc-client-ts";
import { configureTransport, fetch as protocolFetch, takeTokenResponse } from "./transport.js";
import { validateTokens } from "./validation.js";

let installation;
let operation = Promise.resolve();
let settings;
let manager;
let metadata;
let prefix;
let releaseLease;
let leaseName;
let leaseLost = false;
let initialized = false;
let exchangeInFlight = false;
let pageLeaving = false;
let coordinationKey;
let generation = 0;
let targetResource;

function serialize(action) {
    const result = operation.then(action);
    operation = result.catch(() => {});
    return result;
}

function read(key) {
    const value = sessionStorage.getItem(prefix + key);
    return value ? JSON.parse(value) : null;
}

function write(key, value) {
    sessionStorage.setItem(prefix + key, JSON.stringify(value));
}

function sharedState() {
    const value = localStorage.getItem(coordinationKey);
    return value ? JSON.parse(value) : null;
}

function writeShared(pending, expires = Math.floor(Date.now() / 1000) + 86400) {
    localStorage.setItem(coordinationKey, JSON.stringify({ generation, pending, expires }));
}

function verifyGeneration(allowPending = false) {
    const shared = sharedState();
    if (!shared || shared.generation !== generation || (shared.pending && !allowPending)
        || shared.expires <= Math.floor(Date.now() / 1000)) {
        throw new Error("This stored session is stale or its last token exchange was interrupted. Connect again.");
    }
}

function beginExchange() {
    verifyGeneration();
    exchangeInFlight = true;
    write("exchange", true);
    writeShared(true, sharedState().expires);
}

function finishExchange() {
    exchangeInFlight = false;
    sessionStorage.removeItem(prefix + "exchange");
    if (pageLeaving) {
        releaseLease?.();
        releaseLease = undefined;
        leaseLost = true;
        pageLeaving = false;
    }
}

function advanceGeneration(expires) {
    generation++;
    write("generation", generation);
    writeShared(false, expires);
}

function clearStoredSession() {
    for (const key of Object.keys(sessionStorage).filter(key => key.startsWith(prefix))) {
        sessionStorage.removeItem(key);
    }
}

async function fetchJson(url) {
    const response = await protocolFetch(url);
    if (!response.ok) {
        throw new Error("Authentication metadata is unavailable.");
    }
    return response.json();
}

function validateEndpoint(value) {
    const url = new URL(value);
    if (url.protocol !== "https:" || url.origin !== new URL(settings.authority).origin || url.username || url.password || url.hash) {
        throw new Error("Authentication discovery returned an untrusted endpoint.");
    }
}

async function acquireLease(name) {
    if (!navigator.locks) {
        throw new Error("This browser must support Web Locks to protect rotating authentication sessions.");
    }
    return new Promise((resolve, reject) => {
        navigator.locks.request(name, { ifAvailable: true }, lock => {
            if (!lock) {
                resolve(false);
                return;
            }
            return new Promise(release => {
                releaseLease = release;
                resolve(true);
            });
        }).catch(reject);
    });
}

async function clearUser() {
    if (manager) {
        await manager.removeUser();
    }
    if (prefix) {
        sessionStorage.removeItem(prefix + "connection");
        sessionStorage.removeItem(prefix + "pending");
        sessionStorage.removeItem(prefix + "exchange");
    }
}

async function ensureLease() {
    if (leaseLost) {
        if (!(await acquireLease(leaseName))) {
            await clearUser();
            throw new Error("This session is active in another tab. Reload and sign in here again.");
        }
        leaseLost = false;
        try {
            verifyGeneration(exchangeInFlight);
        } catch (error) {
            await clearUser();
            throw error;
        }
    }
}

async function initialize(options) {
    if (initialized) {
        if (settings.authority !== options.authority || settings.client_id !== options.client_id
            || JSON.stringify(settings.customerResources) !== JSON.stringify(options.customerResources)
            || settings.customerResource !== options.customerResource) {
            throw new Error("Configure one provider and its resources at application startup.");
        }
        return;
    }
    settings = options;
    prefix = `customer-auth:${encodeURIComponent(`${options.authority}|${options.client_id}|${options.customerResource}`)}:`;
    let marker = read("tab") || crypto.randomUUID();
    generation = read("generation") || 0;
    write("tab", marker);
    leaseName = "customer-auth:" + marker;
    coordinationKey = "customer-auth:coordination:" + marker;
    const acquired = await acquireLease(leaseName);
    const shared = sharedState();
    const hasStoredConnection = !!read("connection") || !!read("pending") || !!read("exchange");
    const stale = hasStoredConnection && (!shared || shared.pending || shared.generation !== generation
        || shared.expires <= Math.floor(Date.now() / 1000));
    if (!acquired || stale) {
        if (acquired) releaseLease?.();
        clearStoredSession();
        marker = crypto.randomUUID();
        write("tab", marker);
        generation = 0;
        write("generation", generation);
        leaseName = "customer-auth:" + marker;
        coordinationKey = "customer-auth:coordination:" + marker;
        if (!(await acquireLease(leaseName))) {
            throw new Error("Unable to establish a browser authentication session.");
        }
    }
    if (!sharedState()) writeShared(false);
    initialized = true;
}

async function ensureManager() {
    if (manager) {
        return;
    }
    const options = settings;
    configureTransport(options.authority);
    metadata = await fetchJson(new URL(".well-known/openid-configuration", options.authority).href);
    if (metadata.issuer !== options.authority) {
        throw new Error("Authentication discovery issuer does not match the selected provider.");
    }
    for (const endpoint of [metadata.authorization_endpoint, metadata.token_endpoint, metadata.jwks_uri, metadata.revocation_endpoint]) {
        validateEndpoint(endpoint);
    }
    configureTransport(options.authority, metadata.token_endpoint);
    const userStore = new WebStorageStateStore({ store: sessionStorage, prefix: prefix + "user:" });
    const validatedStore = {
        get: key => userStore.get(key),
        remove: key => userStore.remove(key),
        getAllKeys: () => userStore.getAllKeys(),
        async set(key, value) {
            await ensureLease();
            verifyGeneration(true);
            const user = JSON.parse(value);
            const resource = targetResource || settings.customerResource;
            const previous = read("connection");
            const scopedSettings = { ...settings, defaultScopes: scopesFor(resource) };
            const priorScopes = previous?.resourceScopes?.[resource]
                || (resource === settings.customerResource && !previous?.resourceScopes ? previous?.scopes : null)
                || scopesFor(resource);
            const connection = await validateTokens(user, takeTokenResponse(), scopedSettings, metadata,
                previous ? { ...previous, scopes: priorScopes } : null, read("pending"), fetchJson);
            connection.resourceScopes = { ...previous?.resourceScopes, [resource]: connection.scopes };
            connection.tokens = { ...previous?.tokens, [resource]: {
                accessToken: user.access_token, expires: user.expires_at, scopes: user.scope.split(" ").filter(Boolean)
            } };
            // Commit only after signature, nonce, audience and fixed expiry verification.
            await ensureLease();
            verifyGeneration(true);
            await userStore.set(key, value);
            write("connection", connection);
            advanceGeneration(connection.expires);
            sessionStorage.removeItem(prefix + "pending");
        }
    };
    Log.setLevel(Log.NONE);
    manager = new UserManager({
        authority: options.authority,
        client_id: options.client_id,
        redirect_uri: options.redirect_uri,
        response_type: "code",
        response_mode: "query",
        scope: options.defaultScopes.join(" "),
        resource: options.customerResources?.length ? options.customerResources : options.customerResource,
        extraTokenParams: { resource: options.customerResource },
        metadata,
        userStore: validatedStore,
        stateStore: new WebStorageStateStore({ store: sessionStorage, prefix: prefix + "request:" }),
        loadUserInfo: false,
        automaticSilentRenew: false,
        monitorSession: false,
        requestTimeoutInSeconds: 15,
        fetchRequestCredentials: "omit"
    });
}

function localReturn(value) {
    const base = new URL(document.baseURI);
    const destination = new URL(value || base.href, base);
    if (destination.origin !== base.origin || !destination.pathname.startsWith(base.pathname)) {
        throw new Error("The authentication return address must remain within this application.");
    }
    return destination.href;
}

async function currentUser() {
    await ensureLease();
    const connection = read("connection");
    if (!connection) {
        // AuthenticationStateProvider can be queried before the callback component runs.
        // Preserve its pending nonce and state until callback processing completes.
        return null;
    }
    if (connection.expires <= Math.floor(Date.now() / 1000)) {
        await clearUser();
        return null;
    }
    await ensureManager();
    return manager.getUser();
}

function scopesFor(resource) {
    return settings.customerResourceScopes?.[resource] || settings.defaultScopes;
}

async function accessToken(options) {
    const resource = options?.resource || settings.customerResource;
    const resources = settings.customerResources?.length ? settings.customerResources : [settings.customerResource];
    if (!resources.includes(resource)) {
        throw new Error("The API resource was not configured at startup.");
    }
    let user = await currentUser();
    if (!user) {
        return { status: "RequiresRedirect" };
    }
    const requested = options?.scopes || [];
    if (requested.some(scope => !scopesFor(resource).includes(scope))) {
        return { status: "RequiresRedirect" };
    }
    let cached = read("connection")?.tokens?.[resource];
    if (!cached || cached.expires <= Math.floor(Date.now() / 1000) + 30) {
        try {
            if (!user.refresh_token) {
                throw new Error("Interactive sign-in is required.");
            }
            beginExchange();
            targetResource = resource;
            // One shared rotating credential is exchanged serially, including requests for another API.
            user = await manager.signinSilent({ resource,
                extraTokenParams: { resource, scope: (read("connection")?.resourceScopes?.[resource] || (resource === settings.customerResource && !read("connection")?.resourceScopes ? read("connection")?.scopes : null) || scopesFor(resource)).join(" ") } });
            cached = read("connection")?.tokens?.[resource];
        } catch (error) {
            if (error?.error === "invalid_target") {
                // The issuer guarantees no redemption for this explicit resource denial.
                const connection = read("connection");
                if (connection?.tokens) delete connection.tokens[resource];
                write("connection", connection);
                advanceGeneration(connection.expires);
                throw new Error("resource_denied: Access to the requested API is unavailable.");
            }
            await clearUser();
            return { status: "RequiresRedirect" };
        } finally {
            targetResource = undefined;
            finishExchange();
        }
    }
    return {
        status: "Success",
        token: { value: cached.accessToken, expires: new Date(cached.expires * 1000).toISOString(), grantedScopes: cached.scopes }
    };
}

export async function getResourceAccessToken(resource) {
    await install();
    return serialize(async () => {
        const result = await accessToken({ resource });
        if (result.status !== "Success") {
            throw new Error("The connection requires sign-in again.");
        }
        return result.token.value;
    });
}

export function install() {
    installation ??= Promise.resolve().then(() => {
        globalThis.AuthenticationService = {
            init(options) { return serialize(() => initialize(options)); },
            getUser() { return serialize(async () => (await currentUser())?.profile); },
            getAccessToken(options) { return serialize(() => accessToken(options)); },
            signIn(context) {
                return serialize(async () => {
                    await ensureLease();
                    await ensureManager();
                    const returnUrl = localReturn(context?.interactiveRequest?.returnUrl || context?.state?.returnUrl);
                    const nonce = crypto.randomUUID() + crypto.randomUUID();
                    await clearUser();
                    advanceGeneration();
                    write("pending", { nonce });
                    await manager.signinRedirect({
                        nonce,
                        state: { ...context?.state, returnUrl },
                        redirectMethod: "replace"
                    });
                    return { status: "Redirect" };
                });
            },
            completeSignIn(url) {
                return serialize(async () => {
                    await ensureLease();
                    await ensureManager();
                    const callback = new URL(url);
                    const expected = new URL(settings.redirect_uri);
                    const parameters = callback.searchParams;
                    const hasError = parameters.has("error");
                    if (callback.origin !== expected.origin || callback.pathname !== expected.pathname || callback.hash
                        || parameters.getAll("state").length !== 1
                        || (!hasError && parameters.getAll("code").length !== 1)
                        || (hasError && (parameters.getAll("error").length !== 1 || parameters.has("code")))) {
                        throw new Error("Invalid authentication callback address.");
                    }
                    try {
                        beginExchange();
                        const user = await manager.signinRedirectCallback(url);
                        const state = { ...user.state, returnUrl: localReturn(user.state?.returnUrl) };
                        history.replaceState(null, "", expected.pathname);
                        return { status: "Success", state };
                    } catch {
                        await clearUser();
                        history.replaceState(null, "", expected.pathname);
                        return { status: "Failure", errorMessage: "Sign-in could not be verified. Please start again." };
                    } finally {
                        finishExchange();
                    }
                });
            },
            signOut(context) {
                return serialize(async () => {
                    await clearUser();
                    return { status: "Success", state: { ...context?.state, returnUrl: localReturn(context?.state?.returnUrl) } };
                });
            },
            completeSignOut() { return Promise.resolve({ status: "Success" }); }
        };
        globalThis.addEventListener("pagehide", () => {
            if (exchangeInFlight) {
                // Keep the lease while work can finish. A hard unload may release it;
                // the shared nonsecret pending generation then rejects stale clones.
                pageLeaving = true;
                return;
            }
            releaseLease?.();
            releaseLease = undefined;
            leaseLost = initialized;
        });
    });
    return installation;
}

export async function signOut(options) {
    await install();
    return serialize(async () => {
        await clearUser();
        const selected = settings || options;
        const ownedPrefix = `customer-auth:${encodeURIComponent(`${selected.authority}|${selected.client_id}|${selected.customerResource}`)}:`;
        for (const key of Object.keys(sessionStorage).filter(key => key.startsWith(ownedPrefix))) {
            sessionStorage.removeItem(key);
        }
        if (initialized) {
            // Keep the nonsecret tab identity for a new sign-in redirect in this page.
            // Otherwise its callback would mistake the pending transaction for a copied tab.
            write("tab", leaseName.slice("customer-auth:".length));
            if (!leaseLost) {
                advanceGeneration();
            } else {
                write("generation", generation);
            }
        }
    });
}

export async function disconnect() {
    await install();
    return serialize(async () => {
        await ensureLease();
        if (read("connection")) {
            await ensureManager();
        }
        const user = manager ? await manager.getUser() : null;
        if (!user) {
            return;
        }
        try {
            const response = await protocolFetch(metadata.revocation_endpoint, {
                method: "POST",
                headers: { "Content-Type": "application/x-www-form-urlencoded" },
                body: new URLSearchParams({
                    client_id: settings.client_id,
                    token: user.refresh_token || user.access_token,
                    token_type_hint: user.refresh_token ? "refresh_token" : "access_token"
                })
            });
            if (!response.ok) {
                throw new Error("Revocation failed.");
            }
            await clearUser();
        } catch {
            throw new Error("The connection could not be revoked. Your session was retained so you can retry disconnect.");
        }
    });
}
