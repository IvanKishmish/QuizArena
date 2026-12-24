namespace QuizArena.LoadTest.Contracts;

public sealed record RegisterRequest(string NickName, string Email, string Password);