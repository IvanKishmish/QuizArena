import { Link } from "react-router";
import AuthForm from "../components/AuthForm";

export default function LoginPage() {
    return (
        <AuthForm title="Sign in to QuizArena" submitLabel="Sign in">
            Don't have an account? <Link to="/register">Sign up</Link>
        </AuthForm>
    );
}
