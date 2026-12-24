import { createContext, useContext } from "react";
import type { Session } from "../api/session";

export type AuthContextValue =
    | { status: "loading" }
    | { status: "unavailable"; retry: () => void }
    | { status: "anonymous"; signIn: (token: string) => void }
    | { status: "authenticated"; session: Session };

export const AuthContext = createContext<AuthContextValue | undefined>(undefined);

export function useAuth() {
    const auth = useContext(AuthContext);
    if (!auth) throw new Error("Missing AuthProvider");
    return auth;
}

export function useSession() {
    const auth = useAuth();
    if (auth.status !== "authenticated") throw new Error("Expected a signed-in user");
    return auth.session;
}
