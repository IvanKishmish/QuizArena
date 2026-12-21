namespace QuizArena.LoadTest.Contracts;

public sealed record AddQuestionRequest(
    string Text, int QuestionType, int TimeLimitSeconds, int Points, IReadOnlyList<AnswerOptionDto> Options);