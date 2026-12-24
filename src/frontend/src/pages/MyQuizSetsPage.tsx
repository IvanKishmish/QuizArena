import { useEffect, useState } from "react";
import { Link } from "react-router";
import { useSession } from "../context/AuthContext";

type QuizSet = {
    id: string;
    title: string;
    description: string;
};

function QuizList() {
    const session = useSession();
    const [quizSets, setQuizSets] = useState<QuizSet[] | null>(null);
    const [failed, setFailed] = useState(false);
    const [attempt, setAttempt] = useState(0);

    useEffect(() => {
        const controller = new AbortController();
        const { signal } = controller;

        async function load() {
            try {
                const response = await session.request("/api/QuizSets/my", { signal });
                if (!response.ok) throw new Error("Cannot load quizzes");
                const data = await response.json();
                if (!Array.isArray(data)) throw new Error("Invalid quiz list");
                if (!signal.aborted) setQuizSets(data);
            } catch {
                if (!signal.aborted) setFailed(true);
            }
        }

        load();
        return () => controller.abort();
    }, [session, attempt]);

    if (failed) return (
        <>
            <p role="alert">Could not load your quizzes.</p>
            <button onClick={() => {
                setFailed(false);
                setAttempt(value => value + 1);
            }}>Try again</button>
        </>
    );
    if (!quizSets) return <p role="status">Loading quizzes…</p>;
    if (!quizSets.length) return <p className="empty">You don't have any quizzes yet.</p>;

    return quizSets.map(quiz => (
        <article key={quiz.id}>
            <h2><Link to={`/quiz/${quiz.id}`}>{quiz.title}</Link></h2>
            <p>{quiz.description}</p>
        </article>
    ));
}

export default function MyQuizSetsPage() {
    return (
        <main>
            <div className="library-heading">
                <h1>My quizzes</h1>
                <Link className="primary" to="/create-quiz">Create quiz</Link>
            </div>
            <QuizList />
        </main>
    );
}
