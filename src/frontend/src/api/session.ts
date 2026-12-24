import { apiRequest } from "./client.ts";
import { refreshAccessToken } from "./auth.ts";

export type Session = ReturnType<typeof createSession>;

export function createSession(accessToken: string, onEnd: () => void) {
    // Each login owns a separate session. Late responses cannot revive a closed one.
    let current: { token: string } | null = { token: accessToken };
    let refreshing: Promise<void> | null = null;
    let signingOut = false;

    function end() {
        if (!current) return;
        current = null;
        onEnd();
    }

    async function renew() {
        const token = await refreshAccessToken();
        if (!current) return;
        if (token) current = { token };
        else end();
    }

    async function request(path: string, options: RequestInit = {}, isLogout = false) {
        const headers = new Headers(options.headers);
        function send(token: string) {
            headers.set("Authorization", "Bearer " + token);
            return apiRequest(path, { ...options, headers });
        }

        const sent = current;
        if (!sent) throw new Error("Session closed");
        const response = await send(sent.token);
        if (response.status !== 401 || !current || options.signal?.aborted) return response;

        // A slower request may have used the old token before another one renewed it.
        if (signingOut && !isLogout) return response;
        if (current === sent) {
            refreshing ??= renew().finally(() => { refreshing = null; });
            await refreshing;
        }
        if (!current || options.signal?.aborted || (signingOut && !isLogout)) return response;

        const retry = current;
        const result = await send(retry.token);
        if (result.status === 401 && current === retry) end();
        return result;
    }

    async function logout() {
        if (signingOut || !current) return;
        signingOut = true;
        try {
            // Let any cookie rotation finish before asking the server to delete it.
            await refreshing;
            if (!current) return;
            const response = await request("/api/Auth/logout", { method: "POST" }, true);
            if (!response.ok && current) throw new Error("Logout failed");
            end();
        } finally {
            signingOut = false;
        }
    }

    return {
        request(path: string, options?: RequestInit) {
            if (signingOut) return Promise.reject(new Error("Signing out"));
            return request(path, options);
        },
        logout,
    };
}
