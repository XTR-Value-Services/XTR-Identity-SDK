import test from "node:test";
import assert from "node:assert/strict";
import { configureTransport, fetch as protocolFetch, takeTokenResponse } from "../browser/transport.js";

test("protocol transport rejects foreign endpoints and disables redirects and credentials", async () => {
    configureTransport("https://identity.example/", "https://identity.example/connect/token");
    const original = globalThis.fetch;
    const calls = [];
    globalThis.fetch = async (url, options) => {
        calls.push({ url, options });
        return Response.json({ connection_expires_at: 1800000000 });
    };
    try {
        await assert.rejects(protocolFetch("https://attacker.example/token"));
        await assert.rejects(protocolFetch("http://identity.example/token"));
        await protocolFetch("https://identity.example/connect/token", { method: "POST", redirect: "follow", credentials: "include" });
        assert.equal(calls.length, 1);
        assert.equal(calls[0].options.redirect, "error");
        assert.equal(calls[0].options.credentials, "omit");
        assert.ok(calls[0].options.signal instanceof AbortSignal);
        assert.equal(takeTokenResponse().connection_expires_at, 1800000000);
        assert.equal(takeTokenResponse(), undefined);
    } finally {
        globalThis.fetch = original;
    }
});
