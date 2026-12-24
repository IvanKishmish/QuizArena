import test from "node:test";
import assert from "node:assert/strict";
import { createSession } from "../src/api/session.ts";

const reply = status => new Response(null, { status });
const refresh = () => Response.json({ accessToken: "new" });

test("parallel 401s share a refresh and retry with the same method and body", async t => {
    const calls = [];
    t.mock.method(globalThis, "fetch", async (url, options) => {
        assert.equal(options.credentials, "include");
        if (url.endsWith("/refresh")) {
            calls.push("refresh");
            return refresh();
        }
        assert.equal(options.method, "PUT");
        assert.equal(options.body, "{}");
        assert.equal(options.headers.get("Content-Type"), "application/json");
        const auth = options.headers.get("Authorization");
        calls.push(auth);
        return reply(auth === "Bearer old" ? 401 : 204);
    });
    const session = createSession("old", () => assert.fail());
    const save = () => session.request("/quiz", {
        method: "PUT", headers: { "Content-Type": "application/json" }, body: "{}",
    });
    const responses = await Promise.all([save(), save()]);
    assert.deepEqual(responses.map(r => r.status), [204, 204]);
    assert.deepEqual(calls, ["Bearer old", "Bearer old", "refresh", "Bearer new", "Bearer new"]);
});

for (const [label, replies] of [
    ["rejected refresh", [reply(401), reply(401)]],
    ["second 401", [reply(401), refresh(), reply(401)]],
]) {
    test(label + " ends the session once without looping", async t => {
        const end = t.mock.fn();
        t.mock.method(globalThis, "fetch", async () => replies.shift());
        const session = createSession("old", end);
        assert.equal((await session.request("/quiz")).status, 401);
        assert.equal(replies.length, 0);
        await assert.rejects(session.request("/quiz"));
        assert.equal(end.mock.callCount(), 1);
    });
}

test("forbidden resource and failed logout leave the session usable", async t => {
    const replies = [reply(403), reply(503), reply(200)];
    t.mock.method(globalThis, "fetch", async () => replies.shift());
    const session = createSession("old", () => assert.fail());
    assert.equal((await session.request("/quiz")).status, 403);
    await assert.rejects(session.logout());
    assert.equal((await session.request("/quiz")).status, 200);
});

test("logout authorizes the POST and ignores a late 401", async t => {
    const slow = Promise.withResolvers();
    const end = t.mock.fn();
    const fetch = t.mock.method(globalThis, "fetch", async (url, options) => {
        if (url.endsWith("/quiz")) return slow.promise;
        assert.ok(url.endsWith("/api/Auth/logout"));
        assert.equal(options.method, "POST");
        assert.equal(options.credentials, "include");
        assert.equal(options.headers.get("Authorization"), "Bearer old");
        return reply(204);
    });
    const session = createSession("old", end);
    const pending = session.request("/quiz");
    await session.logout();
    slow.resolve(reply(401));
    await pending;
    assert.equal(fetch.mock.callCount(), 2);
    assert.equal(end.mock.callCount(), 1);
});

test("signing out during refresh waits for rotation and cancels pending retries", async t => {
    const started = Promise.withResolvers();
    const rotated = Promise.withResolvers();
    const calls = [];
    const end = t.mock.fn();
    t.mock.method(globalThis, "fetch", async (path, options) => {
        calls.push(path);
        if (path.endsWith("/refresh")) {
            started.resolve();
            return rotated.promise;
        }
        if (path.endsWith("/logout")) {
            assert.equal(options.headers.get("Authorization"), "Bearer new");
            return reply(204);
        }
        return reply(401);
    });
    const session = createSession("old", end);
    const save = session.request("/quiz", { method: "PUT" });
    await started.promise;
    const logout = session.logout();
    rotated.resolve(refresh());
    await Promise.all([save, logout]);
    assert.deepEqual(calls, ["/quiz", "/api/Auth/refresh", "/api/Auth/logout"]);
    assert.equal(end.mock.callCount(), 1);
});

test("late 401 from an older token reuses the already renewed access token", async t => {
    const slow = Promise.withResolvers();
    const calls = [];
    t.mock.method(globalThis, "fetch", async (path, options) => {
        calls.push(path);
        if (path.endsWith("/refresh")) return refresh();
        if (options.headers.get("Authorization") === "Bearer new") return reply(200);
        return path === "/slow" ? slow.promise : reply(401);
    });
    const session = createSession("old", () => assert.fail());
    const pending = session.request("/slow");
    assert.equal((await session.request("/fast")).status, 200);
    slow.resolve(reply(401));
    assert.equal((await pending).status, 200);
    assert.deepEqual(calls, ["/slow", "/fast", "/api/Auth/refresh", "/fast", "/slow"]);
});
