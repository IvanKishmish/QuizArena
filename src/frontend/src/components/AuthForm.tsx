import { useState, type FormEvent, type ReactNode } from "react";
import { authenticate } from "../api/auth";
import { useAuth } from "../context/AuthContext";

function errorMessage(status: number) {
    switch (status) {
        case 400: return "Check your email address, nickname, and password requirements.";
        case 401: return "Incorrect email or password.";
        case 403: return "Access to this account is restricted.";
        case 409: return "This email is already registered. Try signing in.";
        case 429: return "Too many attempts. Try again in a minute.";
        default: return "The server is unavailable. Try again later.";
    }
}

type Props = {
    title: string;
    submitLabel: string;
    registration?: boolean;
    children: ReactNode;
};

export default function AuthForm({ title, submitLabel, registration, children }: Props) {
    const auth = useAuth();
    const [error, setError] = useState("");
    const [busy, setBusy] = useState(false);

    async function submit(event: FormEvent<HTMLFormElement>) {
        event.preventDefault();
        if (auth.status !== "anonymous" || busy) return;
        const fields = new FormData(event.currentTarget);
        const email = String(fields.get("email")).trim();
        const password = String(fields.get("password"));
        const nickName = registration ? String(fields.get("nickName")).trim() : undefined;
        if (nickName !== undefined && nickName.length < 5) {
            setError("Your nickname must contain at least 5 characters, excluding leading and trailing spaces.");
            return;
        }
        setBusy(true);
        setError("");
        try {
            const result = await authenticate({ email, password, nickName });
            if (result.token) auth.signIn(result.token);
            else setError(errorMessage(result.status));
        } catch {
            setError("No response from the server. Check your connection and try again.");
        } finally {
            setBusy(false);
        }
    }

    return (
        <main className="auth">
            <div className="brand">QuizArena</div>
            <h1>{title}</h1>
            <form onSubmit={submit}>
                <label>Email
                    <input type="email" name="email" autoComplete="email" required />
                </label>
                {registration && (
                    <label>Nickname
                        <input name="nickName" autoComplete="nickname" minLength={5} required />
                        <small>At least 5 characters</small>
                    </label>
                )}
                <label>Password
                    <input type="password" name="password" required
                        autoComplete={registration ? "new-password" : "current-password"}
                        minLength={registration ? 8 : undefined} />
                    {registration && <small>Use at least 8 characters, including uppercase and lowercase English letters and a number.</small>}
                </label>
                {error && <p role="alert">{error}</p>}
                <button disabled={busy}>{busy ? "Please wait…" : submitLabel}</button>
            </form>
            <p>{children}</p>
        </main>
    );
}
