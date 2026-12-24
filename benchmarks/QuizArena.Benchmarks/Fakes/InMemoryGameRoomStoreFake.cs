using QuizArena.Application.Common.Interfaces;
using QuizArena.Domain.Entities;

namespace QuizArena.Benchmarks.Fakes;

public sealed class InMemoryGameRoomStoreFake(IReadOnlyDictionary<string, GameRoom> rooms) : IGameRoomStore
{
    public async Task<bool> SaveAsync(GameRoom gameRoom, CancellationToken ct = default)
        => await Task.FromResult(true);

    public Task<GameRoom?> GetByRoomCodeAsync(string roomCode, CancellationToken ct = default)
        => Task.FromResult(rooms.GetValueOrDefault(roomCode));

    public async Task DeleteAsync(string roomCode, CancellationToken ct = default)
        => await Task.CompletedTask;
}
