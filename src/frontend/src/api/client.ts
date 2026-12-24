export function apiRequest(path: string, options: RequestInit = {}) {
    return fetch(path, { ...options, credentials: "include" });
}
