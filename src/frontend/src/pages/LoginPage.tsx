import { Link } from "react-router";
import AuthForm from "../components/AuthForm";

export default function LoginPage() {
    return (
        <AuthForm title="Вход в QuizArena" submitLabel="Войти">
            Нет аккаунта? <Link to="/register">Зарегистрироваться</Link>
        </AuthForm>
    );
}
