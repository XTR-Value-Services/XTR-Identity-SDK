import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { chromium } from "playwright";
import { generateKeyPair, exportJWK, SignJWT } from "jose";
import { createHash, randomUUID } from "node:crypto";

const browser = await chromium.launch({
    ...(process.env.BROWSER_EXECUTABLE ? { executablePath: process.env.BROWSER_EXECUTABLE }
        : process.platform === "win32" ? { channel: "msedge" } : {}),
    headless: true
});
const pair = await generateKeyPair("RS256");
const attacker = await generateKeyPair("RS256");
const key = { ...await exportJWK(pair.publicKey), kid: "current", use: "sig", alg: "RS256" };
const moduleText = await readFile(new URL("../src/Customer.Authentication.BlazorWebAssembly/wwwroot/customer-authentication.js", import.meta.url), "utf8");
const provider = process.env.CUSTOMER_AUTH_PROVIDER;
if (provider) assert.ok(["MCS", "XTR"].includes(provider));
const issuer = provider === "MCS" ? "https://mcsaccount.azurewebsites.net/"
    : provider === "XTR" ? "https://xtraccountserver-bah0h5bqfbb5cje8.centralus-01.azurewebsites.net/"
    : "https://identity.example/";
const app = "https://sdk.example/";
const options = { authority: issuer, client_id: "browser-test", redirect_uri: app + "authentication/login-callback", defaultScopes: ["openid", "profile", "offline_access", "auth.organizations.read"], customerResource: "urn:xtr:authentication-api" };
const connections = new Map();
const codes = new Map();
let refreshCount = 0;
let refreshAttempts = 0;
let invalidSignature = false;
let narrowInitial = false;
let failRefresh = false;
let failRevoke = false;
let refreshGate;
let notifyRefreshStarted;
const consoleErrors = [];
const context = await browser.newContext();
const cors = { "access-control-allow-origin": app.slice(0, -1), "access-control-allow-headers": "content-type", "access-control-allow-methods": "GET,POST,OPTIONS" };

const html = `<!doctype html><html><head><base href="/"></head><body><h1>SDK browser fixture</h1><script type="module">
import * as sdk from '/sdk.js';
window.sdk = sdk;
try {
 await sdk.install();
 await AuthenticationService.init(${JSON.stringify(options)});
 await AuthenticationService.getUser();
 if (location.pathname.includes('login-callback')) {
   window.callback = await AuthenticationService.completeSignIn(location.href);
   if (window.callback.status === 'Success') history.replaceState(null, '', window.callback.state.returnUrl);
 }
 window.ready = true;
} catch (error) { window.failure = error.message; }
</script></body></html>`;

await context.route("**/*", async route => {
    const request = route.request();
    const url = new URL(request.url());
    if (request.method() === "OPTIONS") {
        await route.fulfill({ status: 204, headers: cors });
        return;
    }
    if (url.origin === new URL(app).origin) {
        await route.fulfill({ contentType: url.pathname === "/sdk.js" ? "application/javascript" : "text/html", body: url.pathname === "/sdk.js" ? moduleText : html });
        return;
    }
    assert.equal(url.origin, new URL(issuer).origin, "Protocol traffic must stay on the selected fixture issuer");
    const json = async body => {
        try {
            await route.fulfill({ headers: cors, contentType: "application/json", body: JSON.stringify(body) });
        } catch (error) {
            if (!request.frame().page().isClosed()) throw error;
        }
    };
    if (url.pathname === "/.well-known/openid-configuration") {
        await json({ issuer, authorization_endpoint: issuer + "connect/authorize", token_endpoint: issuer + "connect/token", jwks_uri: issuer + "jwks", revocation_endpoint: issuer + "connect/revoke" });
    } else if (url.pathname === "/jwks") {
        await json({ keys: [key] });
    } else if (url.pathname === "/connect/authorize") {
        assert.equal(url.searchParams.get("response_type"), "code");
        assert.equal(url.searchParams.get("code_challenge_method"), "S256");
        assert.equal(url.searchParams.get("resource"), options.customerResource);
        const code = randomUUID();
        codes.set(code, { nonce: url.searchParams.get("nonce"), challenge: url.searchParams.get("code_challenge"), expires: Math.floor(Date.now() / 1000) + 86400 });
        const callback = options.redirect_uri + "?code=" + code + "&state=" + url.searchParams.get("state");
        await route.fulfill({ contentType: "text/html", body: `<script>location.replace(${JSON.stringify(callback)})</script>` });
    } else if (url.pathname === "/connect/token") {
        const form = new URLSearchParams(request.postData());
        const isRefresh = form.get("grant_type") === "refresh_token";
        if (!isRefresh) assert.equal(form.has("scope"), false, "OpenIddict code exchange must omit scope");
        if (isRefresh) refreshAttempts++;
        if (isRefresh && failRefresh) {
            await route.abort("failed");
            return;
        }
        let connection;
        if (isRefresh) {
            refreshCount++;
            connection = connections.get(form.get("refresh_token"));
            connections.delete(form.get("refresh_token"));
        } else {
            connection = codes.get(form.get("code"));
            codes.delete(form.get("code"));
            assert.equal(createHash("sha256").update(form.get("code_verifier")).digest("base64url"), connection?.challenge);
        }
        if (!connection) {
            await route.fulfill({ status: 400, headers: cors, contentType: "application/json", body: '{"error":"invalid_grant"}' });
            return;
        }
        const accessToken = randomUUID();
        const refreshToken = randomUUID();
        connections.set(refreshToken, connection);
        const hash = createHash("sha256").update(accessToken).digest().subarray(0, 16).toString("base64url");
        const idToken = await new SignJWT({ nonce: connection.nonce, name: "SDK Customer", at_hash: hash })
            .setProtectedHeader({ alg: "RS256", kid: "current" }).setIssuer(issuer).setAudience(options.client_id)
            .setSubject("customer-one").setIssuedAt().setExpirationTime("5m").sign(invalidSignature ? attacker.privateKey : pair.privateKey);
        if (isRefresh && refreshGate) {
            notifyRefreshStarted?.();
            await refreshGate;
        }
        await json({ token_type: "Bearer", access_token: accessToken, refresh_token: refreshToken, id_token: idToken,
            expires_in: isRefresh ? 300 : 1, scope: options.defaultScopes.filter(scope => isRefresh || !narrowInitial || scope !== "auth.organizations.read").join(" "), connection_expires_at: connection.expires });
    } else if (url.pathname === "/connect/revoke") {
        if (failRevoke) {
            await route.fulfill({ status: 503, headers: cors, contentType: "application/json", body: '{}' });
            return;
        }
        const form = new URLSearchParams(request.postData());
        connections.delete(form.get("token"));
        await route.fulfill({ status: 200, headers: cors, contentType: "application/json", body: "{}" });
    } else {
        await route.abort();
    }
});

async function ready(page) {
    await page.waitForFunction(() => window.ready || window.failure);
    assert.equal(await page.evaluate(() => window.failure), undefined);
}

async function login(page) {
    await Promise.all([
        page.waitForURL("**/authentication/login-callback*"),
        page.evaluate(() => AuthenticationService.signIn({ state: { returnUrl: location.origin + "/" }, interactiveRequest: { returnUrl: location.origin + "/" } })).catch(error => {
            if (!error.message.includes("Execution context was destroyed")) throw error;
        })
    ]);
    await ready(page);
}

try {
    const page = await context.newPage();
    page.on("pageerror", error => consoleErrors.push(error.message));
    await page.goto(app);
    await ready(page);
    assert.equal(await page.evaluate(() => AuthenticationService.getUser()), undefined);
    await login(page);
    assert.equal(await page.evaluate(() => window.callback.status), "Success");
    const results = await page.evaluate(() => Promise.all(Array.from({ length: 20 }, () => AuthenticationService.getAccessToken())));
    assert.equal(refreshCount, 1);
    assert.ok(results.every(result => result.status === "Success" && result.token.value === results[0].token.value));
    console.log("PASS code/PKCE/nonce/signature and 20 concurrent callers share one rotated token");

    await page.reload();
    await ready(page);
    assert.equal((await page.evaluate(() => AuthenticationService.getUser())).sub, "customer-one");
    assert.equal(refreshCount, 1);
    console.log("PASS same-tab reload preserves verified session");

    const snapshot = await page.evaluate(() => Object.fromEntries(Object.entries(sessionStorage)));
    const duplicate = await context.newPage();
    await duplicate.addInitScript(values => { for (const [key, value] of Object.entries(values)) sessionStorage.setItem(key, value); }, snapshot);
    await duplicate.goto(app);
    await ready(duplicate);
    assert.equal(await duplicate.evaluate(() => AuthenticationService.getUser()), undefined);
    assert.equal((await page.evaluate(() => AuthenticationService.getUser())).sub, "customer-one");
    console.log("PASS duplicate tab cannot reuse original refresh family");
    await duplicate.close();

    await page.evaluate(() => dispatchEvent(new PageTransitionEvent("pagehide", { persisted: true })));
    assert.equal((await page.evaluate(() => AuthenticationService.getUser())).sub, "customer-one");
    console.log("PASS page lifecycle lease release and reacquisition preserves its session");

    failRefresh = true;
    await page.evaluate(() => {
        const key = Object.keys(sessionStorage).find(key => key.includes(":user:user:"));
        const user = JSON.parse(sessionStorage.getItem(key));
        user.expires_at = Math.floor(Date.now() / 1000) - 1;
        sessionStorage.setItem(key, JSON.stringify(user));
        const connectionKey = Object.keys(sessionStorage).find(key => key.endsWith(":connection"));
        const connection = JSON.parse(sessionStorage.getItem(connectionKey));
        for (const token of Object.values(connection.tokens || {})) token.expires = user.expires_at;
        sessionStorage.setItem(connectionKey, JSON.stringify(connection));
    });
    const attemptsBefore = refreshAttempts;
    const failures = await page.evaluate(() => Promise.all(Array.from({ length: 20 }, () => AuthenticationService.getAccessToken())));
    assert.ok(failures.every(result => result.status === "RequiresRedirect"));
    assert.equal(refreshAttempts, attemptsBefore + 1);
    assert.equal(await page.evaluate(() => AuthenticationService.getUser()), undefined);
    failRefresh = false;
    console.log("PASS uncertain refresh clears session without retry");

    invalidSignature = true;
    await login(page);
    assert.equal(await page.evaluate(() => window.callback.status), "Failure");
    assert.equal(await page.evaluate(() => AuthenticationService.getUser()), undefined);
    invalidSignature = false;
    console.log("PASS forged ID-token signature never becomes authenticated state");

    await login(page);
    assert.equal(await page.evaluate(() => window.callback.status), "Success");
    failRevoke = true;
    await assert.rejects(page.evaluate(() => sdk.disconnect()));
    assert.equal((await page.evaluate(() => AuthenticationService.getUser())).sub, "customer-one");
    failRevoke = false;
    await page.evaluate(() => sdk.disconnect());
    assert.equal(await page.evaluate(() => AuthenticationService.getUser()), undefined);
    console.log("PASS failed revocation retains session for retry; successful disconnect clears it");

    await login(page);
    await page.evaluate(() => {
        const key = Object.keys(sessionStorage).find(key => key.endsWith(":connection"));
        const connection = JSON.parse(sessionStorage.getItem(key));
        connection.expires = Math.floor(Date.now() / 1000) - 1;
        sessionStorage.setItem(key, JSON.stringify(connection));
    });
    const refreshesBeforeExpiry = refreshAttempts;
    assert.equal((await page.evaluate(() => AuthenticationService.getAccessToken())).status, "RequiresRedirect");
    assert.equal(refreshAttempts, refreshesBeforeExpiry);
    assert.equal(await page.evaluate(() => AuthenticationService.getUser()), undefined);
    console.log("PASS absolute connection expiry denies renewal and clears local state");

    await login(page);
    await page.evaluate(() => sdk.signOut());
    assert.equal(await page.evaluate(() => AuthenticationService.getUser()), undefined);
    assert.deepEqual(consoleErrors, []);
    console.log("PASS local sign-out clears authentication; no page errors");

    narrowInitial = true;
    await login(page);
    assert.equal(await page.evaluate(() => window.callback.status), "Success");
    assert.equal((await page.evaluate(() => AuthenticationService.getAccessToken())).status, "RequiresRedirect");
    assert.equal(await page.evaluate(() => AuthenticationService.getUser()), undefined);
    narrowInitial = false;
    console.log("PASS refresh cannot restore startup-requested scopes omitted from original grant");

    for (const hardUnload of [false, true]) {
        const owner = await context.newPage();
        await owner.goto(app);
        await ready(owner);
        await login(owner);
        const oldSnapshot = await owner.evaluate(() => Object.fromEntries(Object.entries(sessionStorage)));
        let releaseRefresh;
        refreshGate = new Promise(resolve => { releaseRefresh = resolve; });
        const refreshStarted = new Promise(resolve => { notifyRefreshStarted = resolve; });
        const refreshResult = owner.evaluate(() => AuthenticationService.getAccessToken()).catch(error => ({ closed: true }));
        await refreshStarted;
        if (hardUnload) {
            await owner.close();
        } else {
            await owner.evaluate(() => dispatchEvent(new PageTransitionEvent("pagehide", { persisted: true })));
        }
        const stale = await context.newPage();
        await stale.addInitScript(values => { for (const [key, value] of Object.entries(values)) sessionStorage.setItem(key, value); }, oldSnapshot);
        await stale.goto(app);
        await ready(stale);
        assert.equal(await stale.evaluate(() => AuthenticationService.getUser()), undefined);
        const attempts = refreshAttempts;
        assert.equal((await stale.evaluate(() => AuthenticationService.getAccessToken())).status, "RequiresRedirect");
        assert.equal(refreshAttempts, attempts);
        releaseRefresh();
        refreshGate = undefined;
        notifyRefreshStarted = undefined;
        const result = await refreshResult;
        if (!hardUnload) {
            assert.equal(result.status, "Success");
            assert.equal((await owner.evaluate(() => AuthenticationService.getUser())).sub, "customer-one");
            await owner.close();
        }
        await stale.close();
        console.log(`PASS delayed refresh with ${hardUnload ? "hard owner unload" : "pagehide"} rejects stale clone without token reuse`);
    }
} finally {
    await context.close();
    await browser.close();
}
