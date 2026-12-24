import { useState } from "react";
import { Link, Navigate, Outlet, Route, Routes } from "react-router";
import { useAuth, useSession } from "./context/AuthContext";
import LoginPage from "./pages/LoginPage";
import RegistrationPage from "./pages/RegistrationPage";
import CreateQuizPage from "./pages/CreateQuizPage";
import MyQuizSetsPage from "./pages/MyQuizSetsPage";
import QuizDetailsPage from "./pages/QuizDetailsPage";
import NotFoundPage from "./pages/NotFoundPage";

function HostLayout() {
    const session = useSession();
    const [busy, setBusy] = useState(false);
    const [failed, setFailed] = useState(false);

    async function logout() {
        setBusy(true);
        setFailed(false);
        try {
            await session.logout();
        } catch {
            setFailed(true);
        } finally {
            setBusy(false);
        }
    }

    return (
        <>
            <header>
                <Link className="brand" to="/my-quizzes">QuizArena</Link>
                <button className="secondary" disabled={busy} onClick={logout}>
                    {busy ? "Signing out…" : "Sign out"}
                </button>
            </header>
            {failed && <p role="alert">Could not sign out. Check your connection and try again.</p>}
            <Outlet />
        </>
    );
}

function App() {
    const auth = useAuth();
    if (auth.status === "loading") {
        return <main role="status">Checking your session…</main>;
    }
    if (auth.status === "unavailable") {
        return (
            <main>
                <h1>Could not verify your session</h1>
                <p>Check your connection. If you've tried several times, wait a minute before trying again.</p>
                <button onClick={auth.retry}>Try again</button>
            </main>
        );
    }

    const signedIn = auth.status === "authenticated";
    const home = <Navigate replace to={signedIn ? "/my-quizzes" : "/login"} />;
    return (
        <Routes>
            <Route path="/" element={home} />
            <Route path="/login" element={signedIn ? home : <LoginPage />} />
            <Route path="/register" element={signedIn ? home : <RegistrationPage />} />
            <Route element={signedIn ? <HostLayout /> : home}>
                <Route path="/my-quizzes" element={<MyQuizSetsPage />} />
                <Route path="/create-quiz" element={<CreateQuizPage />} />
                <Route path="/quiz/:id" element={<QuizDetailsPage />} />
            </Route>
            <Route path="*" element={<NotFoundPage />} />
        </Routes>
    );
}

export default App;
