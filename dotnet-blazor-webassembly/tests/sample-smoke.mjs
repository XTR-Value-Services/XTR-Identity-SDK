import assert from "node:assert/strict";
import { mkdir } from "node:fs/promises";
import { dirname, resolve } from "node:path";
import { chromium } from "playwright";

const address = new URL(process.argv[2] || "https://localhost:7443/");
const provider = process.env.CUSTOMER_AUTH_PROVIDER || "MCS";
assert.ok(["MCS", "XTR"].includes(provider), "Select a supported provider for the sample smoke test.");
const screenshot = resolve(process.argv[3] || "artifacts/wasm-sample-smoke.png");
const browser = await chromium.launch({
    ...(process.env.BROWSER_EXECUTABLE ? { executablePath: process.env.BROWSER_EXECUTABLE }
        : process.platform === "win32" ? { channel: "msedge" } : {}),
    headless: true
});
const context = await browser.newContext({ ignoreHTTPSErrors: true });
const externalRequests = [];
const pageErrors = [];
const consoleErrors = [];
let page;
await context.route("**/*", route => {
    const url = new URL(route.request().url());
    if (url.origin !== address.origin) {
        externalRequests.push(url.origin + url.pathname);
        return route.abort("blockedbyclient");
    }
    return route.continue();
});

try {
    const runtime = await context.request.get(new URL("_framework/dotnet.js", address).href);
    if (!runtime.headers()["content-type"]) {
        console.error(JSON.stringify({ runtimeStatus: runtime.status(), runtimeHeaders: runtime.headers(), runtimeBodyPrefix: (await runtime.text()).slice(0, 160) }, null, 2));
    }
    assert.equal(runtime.status(), 200, "The sample host must serve the compiled WASM runtime.");
    assert.match(runtime.headers()["content-type"] || "", /javascript/, "dotnet.js must be served with a JavaScript MIME type.");
    page = await context.newPage();
    page.on("pageerror", error => pageErrors.push(error.message));
    page.on("console", message => {
        if (message.type() === "error") consoleErrors.push(message.text());
    });
    await page.goto(new URL("customer-account", address).href);
    await page.getByRole("heading", { name: `${provider} account`, exact: true }).waitFor({ timeout: 60000 });
    await page.getByRole("button", { name: `Connect ${provider}`, exact: true }).waitFor();
    assert.equal(await page.locator("#blazor-error-ui").isVisible(), false);
    console.log(`PASS compiled library route renders ${provider} account and Connect button`);

    const bundle = await context.request.get(new URL("_content/Customer.Authentication.BlazorWebAssembly/customer-authentication.js", address).href);
    assert.equal(bundle.status(), 200);
    assert.match(await bundle.text(), /validateTokens/);
    const notices = await context.request.get(new URL("_content/Customer.Authentication.BlazorWebAssembly/THIRD-PARTY-NOTICES.txt", address).href);
    assert.equal(notices.status(), 200);
    assert.match(await notices.text(), /oidc-client-ts/);
    console.log("PASS browser bundle and third-party notices served through static web assets");

    await page.getByRole("link", { name: "Home", exact: true }).click();
    await page.getByRole("heading", { name: "Customer Authentication", exact: true }).waitFor();
    await page.getByRole("button", { name: "Read profile", exact: true }).click();
    if (process.argv.includes("--diagnostics")) {
        console.log("Diagnostics: " + JSON.stringify(await page.evaluate(async () => ({
            service: typeof globalThis.AuthenticationService,
            locks: await navigator.locks.query(),
            storageKeys: Object.keys(sessionStorage),
            tokenResult: await Promise.race([
                globalThis.AuthenticationService?.getAccessToken(),
                new Promise(resolve => setTimeout(() => resolve("timed out"), 2000))
            ])
        }))));
    }
    await page.getByRole("status").filter({ hasText: "Connect your account to read your profile." }).waitFor();
    assert.equal(await page.locator("#blazor-error-ui").isVisible(), false);
    console.log("PASS host router and anonymous typed API call show safe connect message");

    await page.getByRole("link", { name: "Customer account", exact: true }).click();
    await page.getByRole("button", { name: `Connect ${provider}`, exact: true }).waitFor();
    await page.reload();
    await page.getByRole("button", { name: `Connect ${provider}`, exact: true }).waitFor();
    assert.deepEqual(externalRequests, [], "Anonymous account UI must not contact production providers.");
    assert.deepEqual(pageErrors, []);
    assert.deepEqual(consoleErrors, []);
    await mkdir(dirname(screenshot), { recursive: true });
    await page.screenshot({ path: screenshot, fullPage: true });
    console.log("PASS direct route reload, zero external requests, and no browser errors");
    console.log("Screenshot: " + screenshot);
} catch (error) {
    console.error(JSON.stringify({
        url: page?.url(),
        body: page ? await page.locator("body").innerText().catch(() => "unavailable") : "unavailable",
        pageErrors,
        consoleErrors,
        externalRequests
    }, null, 2));
    throw error;
} finally {
    await context.close();
    await browser.close();
}
