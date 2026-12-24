import { Link } from "react-router";
import AuthForm from "../components/AuthForm";

export default function RegistrationPage() {
    return (
        <AuthForm registration title="Регистрация" submitLabel="Зарегистрироваться">
            Уже есть аккаунт? <Link to="/login">Войти в аккаунт</Link>
        </AuthForm>
    );
}
