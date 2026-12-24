import type { Question } from "../types/question";

type QuestionCardProps = {
    question: Question;
    onDelete: (questionId: string) => void;
};

function QuestionCard({ question, onDelete }: QuestionCardProps) {
    return (
        <>
            <h3>{question.text}</h3>
            <p>Points: {question.points}</p>
            <p>Time limit: {question.timeLimitSeconds} s</p>
            {question.options.map((option) => (
                <p key={option.orderIndex}>
                    {option.text}
                    {option.isCorrect && " — correct"}
                </p>
            ))}
            <button
                type="button"
                onClick={() => onDelete(question.id)}
            >
                Delete question
            </button>
        </>
    )
}

export default QuestionCard;