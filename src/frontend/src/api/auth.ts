export const API_URL = "http://localhost:5000";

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
    const response = await fetch(API_URL + "/api/Auth/" + action, {
        method: "POST",
        credentials: "include",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(credentials),
    });
    if (!response.ok) {
        return { status: response.status, token: null };
    }
    return { status: response.status, token: await readToken(response) };
}

async function performRefresh() {
    const response = await fetch(API_URL + "/api/Auth/refresh", {
        method: "POST",
        credentials: "include",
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
