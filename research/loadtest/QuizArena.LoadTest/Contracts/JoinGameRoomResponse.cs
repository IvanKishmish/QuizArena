namespace QuizArena.LoadTest.Contracts;

public sealed record JoinGameRoomResponse(Guid ParticipantId, string ParticipantToken);