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
