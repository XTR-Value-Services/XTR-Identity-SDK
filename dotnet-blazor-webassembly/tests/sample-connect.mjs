import assert from "node:assert/strict";
import { chromium } from "playwright";

const address = new URL(process.argv[2] || "https://localhost:7443/");
const provider = process.env.CUSTOMER_AUTH_PROVIDER || "MCS";
assert.ok(["MCS", "XTR"].includes(provider));
const issuer = provider === "MCS"
    ? "https://mcsaccount.azurewebsites.net/"
    : "https://xtraccountserver-bah0h5bqfbb5cje8.centralus-01.azurewebsites.net/";
const browser = await chromium.launch({
    ...(process.env.BROWSER_EXECUTABLE ? { executablePath: process.env.BROWSER_EXECUTABLE }
        : process.platform === "win32" ? { channel: "msedge" } : {}),
    headless: true
});
const context = await browser.newContext();
const unexpected = [];
const errors = [];
let authorization;
let discoveryRequests = 0;
const fixture = process.env.CUSTOMER_AUTH_FIXTURE_CONFIG === "1";
const fixtureConfiguration = { CustomerAuthentication: { Provider: provider, ClientId: `fixture-${provider.toLowerCase()}-wasm` } };
const cors = { "access-control-allow-origin": address.origin };
// Keep the compiled application real, but fulfill every provider request locally.
await context.route("**/*", async route => {
    const request = route.request();
    const url = new URL(request.url());
    if (fixture && url.origin === address.origin && /\/appsettings(?:\.[^/]+)?\.json$/.test(url.pathname)) {
        await route.fulfill({ contentType: "application/json", body: JSON.stringify(fixtureConfiguration) });
        return;
    }
    if (url.origin === address.origin) {
        await route.continue();
        return;
    }
    if (request.method() === "GET" && url.href === issuer + ".well-known/openid-configuration") {
        discoveryRequests++;
        await route.fulfill({ contentType: "application/json", headers: cors, body: JSON.stringify({
            issuer,
            authorization_endpoint: issuer + "connect/authorize",
            token_endpoint: issuer + "connect/token",
            jwks_uri: issuer + "jwks",
            revocation_endpoint: issuer + "connect/revoke"
        }) });
        return;
    }
    if (request.method() === "GET" && url.origin === new URL(issuer).origin && url.pathname === "/connect/authorize") {
        authorization = url;
        await route.fulfill({ contentType: "text/html", body: "<!doctype html><h1>SDK authorization fixture</h1>" });
        return;
    }
    unexpected.push(url.origin + url.pathname);
    await route.abort("blockedbyclient");
});
try {
    const configuration = fixture ? fixtureConfiguration : await (await context.request.get(new URL("appsettings.json", address).href)).json();
    assert.equal(configuration.CustomerAuthentication.Provider, provider);
    const page = await context.newPage();
    page.on("pageerror", error => errors.push(error.message));
    await page.goto(new URL("customer-account", address).href);
    const connect = page.getByRole("button", { name: `Connect ${provider}`, exact: true });
    await connect.waitFor({ timeout: 60000 });
    await connect.click();
    await page.getByRole("heading", { name: "SDK authorization fixture", exact: true }).waitFor({ timeout: 10000 });
    assert.equal(discoveryRequests, 1);
    assert.equal(authorization.searchParams.get("client_id"), configuration.CustomerAuthentication.ClientId);
    assert.equal(authorization.searchParams.get("redirect_uri"), new URL("authentication/login-callback", address).href);
    assert.equal(authorization.searchParams.get("response_type"), "code");
    assert.equal(authorization.searchParams.get("code_challenge_method"), "S256");
    assert.match(authorization.searchParams.get("code_challenge"), /^[A-Za-z0-9_-]{43}$/);
    assert.ok(authorization.searchParams.get("state"));
    assert.ok(authorization.searchParams.get("nonce"));
    assert.equal(authorization.searchParams.get("resource"), "urn:xtr:authentication-api");
    assert.equal(authorization.searchParams.get("prompt"), "consent");
    const scopes = authorization.searchParams.get("scope").split(" ");
    for (const scope of ["openid", "profile", "offline_access", "auth.profile.read", "auth.organizations.read"]) {
        assert.ok(scopes.includes(scope), `Missing requested scope: ${scope}`);
    }
    assert.deepEqual(unexpected, []);
    assert.deepEqual(errors, []);
    console.log(`${provider}: fixture configuration=${fixture}`);
    console.log("PASS compiled Connect button navigates through the packaged login route to the intercepted issuer");
    console.log("PASS authorization request has the assigned client, callback, resource, scopes, state, nonce, and S256 PKCE");
    console.log("PASS provider requests are fulfilled locally; no production sign-in or token exchange");
} finally {
    await context.close();
    await browser.close();
}
