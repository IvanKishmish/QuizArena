import test from "node:test";
import assert from "node:assert/strict";
import { authenticate, refreshAccessToken } from "../src/api/auth.ts";

test("login and registration use the cookie contract", async t => {
    const fetch = t.mock.method(globalThis, "fetch", async () =>
        Response.json({ accessToken: "access" }));
    const credentials = { email: "host@example.invalid", password: "example" };
    for (const action of ["login", "register"]) {
        const input = action === "login" ? credentials : { ...credentials, nickName: "Player" };
        assert.equal((await authenticate(input)).token, "access");
        const [url, options] = fetch.mock.calls.at(-1).arguments;
        assert.ok(url.endsWith("/api/Auth/" + action));
        assert.equal(options.credentials, "include");
        assert.deepEqual(JSON.parse(options.body), input);
    }
});

test("parallel refreshes share a single bodyless POST, then release it", async t => {
    const fetch = t.mock.method(globalThis, "fetch", async () =>
        Response.json({ accessToken: "updated" }));
    assert.deepEqual(await Promise.all([refreshAccessToken(), refreshAccessToken()]),
        ["updated", "updated"]);
    assert.equal(fetch.mock.callCount(), 1);
    const [url, options] = fetch.mock.calls[0].arguments;
    assert.ok(url.endsWith("/api/Auth/refresh"));
    assert.deepEqual(options, { method: "POST", credentials: "include" });
    await refreshAccessToken();
    assert.equal(fetch.mock.callCount(), 2);
});

test("a temporary failure or malformed response is distinct from a lost session", async t => {
    const responses = [new Response(null, { status: 503 }), Response.json({}),
        new Response(null, { status: 401 }), new Response(null, { status: 403 })];
    t.mock.method(globalThis, "fetch", async () => responses.shift());
    await assert.rejects(refreshAccessToken());
    await assert.rejects(refreshAccessToken());
    assert.equal(await refreshAccessToken(), null);
    assert.equal(await refreshAccessToken(), null);
});
