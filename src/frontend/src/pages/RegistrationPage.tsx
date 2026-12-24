import { Link } from "react-router";
import AuthForm from "../components/AuthForm";

export default function RegistrationPage() {
    return (
        <AuthForm registration title="Create an account" submitLabel="Sign up">
            Already have an account? <Link to="/login">Sign in</Link>
        </AuthForm>
    );
}
