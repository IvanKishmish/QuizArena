import { useState, type FormEvent, type ReactNode } from "react";
import { authenticate } from "../api/auth";
import { useAuth } from "../context/AuthContext";

function errorMessage(status: number) {
    switch (status) {
        case 400: return "Проверьте адрес почты, никнейм и требования к паролю.";
        case 401: return "Неверная почта или пароль.";
        case 403: return "Вход в этот аккаунт ограничен.";
        case 409: return "Эта почта уже зарегистрирована. Попробуйте войти.";
        case 429: return "Слишком много попыток. Попробуйте через минуту.";
        default: return "Сервер недоступен. Попробуйте позже.";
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
            setError("Никнейм должен содержать минимум 5 символов без пробелов по краям.");
            return;
        }
        setBusy(true);
        setError("");
        try {
            const result = await authenticate({ email, password, nickName });
            if (result.token) auth.signIn(result.token);
            else setError(errorMessage(result.status));
        } catch {
            setError("Нет ответа от сервера. Проверьте соединение и попробуйте снова.");
        } finally {
            setBusy(false);
        }
    }

    return (
        <main className="auth">
            <div className="brand">QuizArena</div>
            <h1>{title}</h1>
            <form onSubmit={submit}>
                <label>Электронная почта
                    <input type="email" name="email" autoComplete="email" required />
                </label>
                {registration && (
                    <label>Никнейм
                        <input name="nickName" autoComplete="nickname" minLength={5} required />
                        <small>От 5 символов</small>
                    </label>
                )}
                <label>Пароль
                    <input type="password" name="password" required
                        autoComplete={registration ? "new-password" : "current-password"}
                        minLength={registration ? 8 : undefined} />
                    {registration && <small>От 8 символов, заглавная и строчная латинские буквы и цифра</small>}
                </label>
                {error && <p role="alert">{error}</p>}
                <button disabled={busy}>{busy ? "Подождите…" : submitLabel}</button>
            </form>
            <p>{children}</p>
        </main>
    );
}
