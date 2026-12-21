namespace QuizArena.LoadTest.Contracts;

public sealed record AnswerOptionDto(string Text, bool IsCorrect, int OrderIndex);