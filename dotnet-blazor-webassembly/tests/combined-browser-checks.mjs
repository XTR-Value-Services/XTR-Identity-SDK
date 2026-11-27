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
const authentication = "urn:xtr:authentication-api";
const valuation = "urn:xtr:valuation-api";
options.customerResources = [authentication, valuation];
options.customerResourceScopes = {
    [authentication]: [...options.defaultScopes],
    [valuation]: ["openid", "profile", "offline_access", "valuation.models.read", "valuation.plugins.read"]
};
options.defaultScopes.push("valuation.models.read", "valuation.plugins.read");
let browserCount = 0;
let rejectValuation = false;
let narrowInitial = false;
let narrowFirstValuation = false;
let valuationResponses = 0;
let revoked = 0;
const connections = new Map();
const codes = new Map();
let refreshCount = 0;
let refreshAttempts = 0;
let invalidSignature = false;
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
        browserCount++;
        assert.deepEqual(url.searchParams.getAll("resource").sort(), [authentication, valuation]);
        assert.equal(url.searchParams.get("scope"), options.defaultScopes.join(" "));
        const code = randomUUID();
        codes.set(code, { nonce: url.searchParams.get("nonce"), challenge: url.searchParams.get("code_challenge"), expires: Math.floor(Date.now() / 1000) + 86400 });
        const callback = options.redirect_uri + "?code=" + code + "&state=" + url.searchParams.get("state");
        await route.fulfill({ contentType: "text/html", body: `<script>location.replace(${JSON.stringify(callback)})</script>` });
    } else if (url.pathname === "/connect/token") {
        const form = new URLSearchParams(request.postData());
        const resource = form.get("resource");
        assert.ok([authentication, valuation].includes(resource));
        const isRefresh = form.get("grant_type") === "refresh_token";
        if (!isRefresh) assert.equal(form.has("scope"), false, "OpenIddict code exchange must omit scope");
        if (isRefresh && rejectValuation && resource === valuation) {
            await route.fulfill({ status: 400, headers: cors, contentType: "application/json", body: '{"error":"invalid_target"}' });
            return;
        }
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
        const accessToken = resource + ":" + randomUUID();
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
        let responseScopes = options.customerResourceScopes[resource];
        if (!isRefresh && narrowInitial) responseScopes = responseScopes.filter(scope => scope !== "auth.organizations.read");
        if (resource === valuation && ++valuationResponses === 1 && narrowFirstValuation) {
            responseScopes = responseScopes.filter(scope => scope !== "valuation.plugins.read");
        }
        await json({ token_type: "Bearer", access_token: accessToken, refresh_token: refreshToken, id_token: idToken,
            expires_in: isRefresh ? 300 : 1, scope: responseScopes.join(" "), connection_expires_at: connection.expires });
    } else if (url.pathname === "/connect/revoke") {
        if (failRevoke) {
            await route.fulfill({ status: 503, headers: cors, contentType: "application/json", body: '{}' });
            return;
        }
        const form = new URLSearchParams(request.postData());
        assert.ok(connections.has(form.get("token")), "disconnect must revoke the latest shared refresh credential");
        revoked++;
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

async function expire(page, resource) {
    await page.evaluate(resource => {
        const key = Object.keys(sessionStorage).find(key => key.endsWith(":connection"));
        const connection = JSON.parse(sessionStorage.getItem(key));
        if (connection.tokens?.[resource]) connection.tokens[resource].expires = Math.floor(Date.now() / 1000) - 1;
        sessionStorage.setItem(key, JSON.stringify(connection));
    }, resource);
}

try {
    const page = await context.newPage();
    await page.goto(app);
    await ready(page);
    await login(page);
    assert.equal(await page.evaluate(() => window.callback.status), "Success");
    const results = await page.evaluate(resources => Promise.all(Array.from({ length: 30 }, (_, index) =>
        sdk.getResourceAccessToken(resources[index % 2]))), [authentication, valuation]);
    assert.equal(browserCount, 1, "all resources share one browser consent");
    assert.equal(refreshCount, 2, "one refresh per uncached/expired target under contention");
    assert.ok(results.every((token, index) => token.startsWith(index % 2 ? valuation : authentication)));
    assert.equal(new Set(results).size, 2);
    assert.equal(connections.size, 1, "only one shared rotating credential remains");
    await page.reload();
    await ready(page);
    assert.equal(await page.evaluate(resource => sdk.getResourceAccessToken(resource), valuation), results[1]);
    assert.equal(refreshCount, 2, "reload keeps both validated API caches");
    console.log("PASS one combined browser consent, serialized cross-resource refresh, audience-specific cache, reload persistence");

    const snapshot = await page.evaluate(() => Object.fromEntries(Object.entries(sessionStorage)));
    const duplicate = await context.newPage();
    await duplicate.addInitScript(values => { for (const [key, value] of Object.entries(values)) sessionStorage.setItem(key, value); }, snapshot);
    await duplicate.goto(app);
    await ready(duplicate);
    await assert.rejects(duplicate.evaluate(resource => sdk.getResourceAccessToken(resource), valuation));
    assert.equal(refreshCount, 2);
    await duplicate.close();
    console.log("PASS duplicate tab cannot spend shared credential for either API");

    await expire(page, valuation);
    rejectValuation = true;
    await assert.rejects(page.evaluate(resource => sdk.getResourceAccessToken(resource), valuation), /resource_denied/);
    await expire(page, authentication);
    assert.ok((await page.evaluate(resource => sdk.getResourceAccessToken(resource), authentication)).startsWith(authentication));
    assert.equal(refreshCount, 3, "explicit target denial did not consume the shared credential");
    assert.equal(browserCount, 1);
    rejectValuation = false;
    assert.ok((await page.evaluate(resource => sdk.getResourceAccessToken(resource), valuation)).startsWith(valuation));
    console.log("PASS invalid_target preserves other API and the shared refresh family");

    await assert.rejects(page.evaluate(() => sdk.getResourceAccessToken("urn:unconfigured")));
    await page.evaluate(() => sdk.disconnect());
    assert.equal(revoked, 1);
    assert.equal(connections.size, 0);
    await assert.rejects(page.evaluate(resource => sdk.getResourceAccessToken(resource), authentication));
    await assert.rejects(page.evaluate(resource => sdk.getResourceAccessToken(resource), valuation));
    console.log("PASS disconnect revokes one shared family and clears both API caches");

    await login(page);
    await page.evaluate(resource => sdk.getResourceAccessToken(resource), valuation);
    await expire(page, authentication);
    failRefresh = true;
    const attempts = refreshAttempts;
    await assert.rejects(page.evaluate(resource => sdk.getResourceAccessToken(resource), authentication));
    await assert.rejects(page.evaluate(resource => sdk.getResourceAccessToken(resource), valuation));
    assert.equal(refreshAttempts, attempts + 1);
    assert.equal(await page.evaluate(() => AuthenticationService.getUser()), undefined);
    console.log("PASS ambiguous response ends all resource access without replay");
    failRefresh = false;
    narrowInitial = true;
    await login(page);
    assert.equal(await page.evaluate(() => window.callback.status), "Success");
    await assert.rejects(page.evaluate(resource => sdk.getResourceAccessToken(resource), authentication));
    assert.equal(await page.evaluate(() => AuthenticationService.getUser()), undefined);
    narrowInitial = false;
    console.log("PASS combined primary resource cannot restore a narrowed scope");

    narrowFirstValuation = true;
    valuationResponses = 0;
    await login(page);
    await page.evaluate(resource => sdk.getResourceAccessToken(resource), valuation);
    await expire(page, valuation);
    await assert.rejects(page.evaluate(resource => sdk.getResourceAccessToken(resource), valuation));
    assert.equal(await page.evaluate(() => AuthenticationService.getUser()), undefined);
    console.log("PASS secondary resource remembers its original narrowed scopes");
} finally {
    await context.close();
    await browser.close();
}
