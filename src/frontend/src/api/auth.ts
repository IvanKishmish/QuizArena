import { apiRequest } from "./client.ts";

export type Credentials = {
    email: string;
    password: string;
    nickName?: string;
};

async function readToken(response: Response): Promise<string> {
    const data = await response.json();
    if (typeof data?.accessToken !== "string" || !data.accessToken.trim()) {
        throw new Error("Missing access token");
    }
    return data.accessToken;
}

export async function authenticate(credentials: Credentials) {
    const action = credentials.nickName === undefined ? "login" : "register";
    const response = await apiRequest("/api/Auth/" + action, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(credentials),
    });
    if (!response.ok) {
        return { status: response.status, token: null };
    }
    return { status: response.status, token: await readToken(response) };
}

async function performRefresh() {
    const response = await apiRequest("/api/Auth/refresh", {
        method: "POST",
    });
    if (response.status === 401 || response.status === 403) return null;
    if (!response.ok) throw new Error("Session check failed: " + response.status);
    return readToken(response);
}

// The server rotates the cookie. Concurrent requests must share one refresh.
let refreshPromise: Promise<string | null> | null = null;

export function refreshAccessToken() {
    if (!refreshPromise) {
        refreshPromise = performRefresh().finally(() => {
            refreshPromise = null;
        });
    }
    return refreshPromise;
}
