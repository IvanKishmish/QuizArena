import { useState, type ChangeEvent, type FormEvent } from "react";
import { useNavigate } from "react-router";

import { useSession } from "../context/AuthContext";

function CreateQuizPage() {
    const session = useSession();
    const [error, setError] = useState("");
    const [busy, setBusy] = useState(false);
    const navigate = useNavigate();

    const [title, setTitle] = useState("");
    const [description, setDescription] = useState("");

    function handleTitleChange(event: ChangeEvent<HTMLInputElement>) {
        setTitle(event.target.value);
    };

    function handleDescriptionChange(event: ChangeEvent<HTMLTextAreaElement>) {
        setDescription(event.target.value);
    };

    async function handleSubmit(event: FormEvent<HTMLFormElement>) {
        event.preventDefault();
        if (busy) return;
        setBusy(true);
        setError("");
        try {
            const response = await session.request("/api/QuizSets", {
                method: "POST",
                headers: { "Content-Type": "application/json" },
                body: JSON.stringify({ title, description }),
            });
            if (response.ok) navigate("/my-quizzes");
            else setError("Could not create the quiz. Check the title and description.");
        } catch {
            setError("No response from the server. Try again.");
        } finally {
            setBusy(false);
        }
    }
    return (
        <main>
            <h1>Create quiz</h1>

            <form onSubmit={handleSubmit}>
                <label htmlFor="title">Title:</label><br />
                <input
                    id="title"
                    type="text"
                    value={title}
                    onChange={handleTitleChange}
                />

                <br /><br />

                <label htmlFor="description">Description:</label><br />
                <textarea
                    id="description"
                    value={description}
                    onChange={handleDescriptionChange}
                />

                <br /><br />

                {error && <p role="alert">{error}</p>}
                <button disabled={busy} type="submit">
                    Create quiz
                </button>
            </form>
        </main>
    );
}

export default CreateQuizPage;
