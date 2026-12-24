import { useEffect, useState, type ReactNode } from "react";
import { refreshAccessToken } from "../api/auth";
import { createSession } from "../api/session";
import { AuthContext, type AuthContextValue } from "./AuthContext";

function AuthProvider({ children }: { children: ReactNode }) {
    const [auth, setAuth] = useState<AuthContextValue>({ status: "loading" });
    const [attempt, setAttempt] = useState(0);

    useEffect(() => {
        let active = true;

        function signOut() {
            if (active) setAuth({ status: "anonymous", signIn });
        }

        function signIn(token: string) {
            if (active) setAuth({ status: "authenticated", session: createSession(token, signOut) });
        }

        function retry() {
            setAuth({ status: "loading" });
            setAttempt(value => value + 1);
        }

        refreshAccessToken()
            .then(token => token ? signIn(token) : signOut())
            .catch(() => {
                if (active) setAuth({ status: "unavailable", retry });
            });

        return () => { active = false; };
    }, [attempt]);

    return <AuthContext.Provider value={auth}>{children}</AuthContext.Provider>;
}

export default AuthProvider;
