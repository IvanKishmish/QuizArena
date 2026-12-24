using Npgsql;

namespace QuizArena.ConsistencyTest.Strategies;

// КОНТРОЛЬНА ГРУПА: жодного захисту від конкурентного доступу.
//
// Навмисно відтворює патерн, який ЗАРАЗ реально використовує production
// JoinGameRoomCommandHandler + GameRoomStore.SaveAsync (Redis: GET цілого
// знімка кімнати -> AddParticipant у C# -> SET цілого знімка назад) - той
// самий за суттю read-check-then-write без атомарності, тільки тут на
// Postgres, щоб чесно порівнювати з PostgresOptimisticJoinStrategy на ОДНІЙ
// і тій самій БД (так порівняння латентності буде саме про механізм
// захисту, а не про "яка БД швидша" - див. research/consistency/README.md).
public sealed class NaiveJoinStrategy(NpgsqlDataSource dataSource) : IJoinStrategy
{
    // Власний, ізольований від продакшену рядок-ресурс: GameRoom у реальному
    // коді взагалі не має відображення в PostgreSQL (живе виключно як
    // JSON-знімок у Redis). Тому - окрема дослідницька таблиця, а не existing
    // production-схема.
    private static readonly Guid ResourceId = Guid.Parse("00000000-0000-0000-0000-0000000000a1");

    public JoinStrategyKind Kind => JoinStrategyKind.Naive;

    public async Task ResetAsync(int availableSlots, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = connection.CreateCommand();

        command.CommandText = """
            INSERT INTO research.h3_room_slots (id, max_participants, current_count, version)
            VALUES (@id, @max, 0, 0)
            ON CONFLICT (id) DO UPDATE
                SET max_participants = EXCLUDED.max_participants,
                    current_count = 0,
                    version = 0
            """;
        command.Parameters.AddWithValue("id", ResourceId);
        command.Parameters.AddWithValue("max", availableSlots);

        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<bool> TryJoinAsync(CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        int currentCount;
        int maxParticipants;

        await using (var selectCommand = connection.CreateCommand())
        {
            selectCommand.CommandText =
                "SELECT current_count, max_participants FROM research.h3_room_slots WHERE id = @id";
            selectCommand.Parameters.AddWithValue("id", ResourceId);

            await using var reader = await selectCommand.ExecuteReaderAsync(ct);
            await reader.ReadAsync(ct);
            currentCount = reader.GetInt32(0);
            maxParticipants = reader.GetInt32(1);
        }

        // Перевірка капасіті - в КОДІ, на щойно зчитаному, але вже потенційно
        // застарілому значенні. Саме тут гонка: між цим SELECT і наступним
        // UPDATE будь-яка кількість інших спроб може встигнути пройти той
        // самий шлях з тим самим "застарілим" currentCount.
        if (currentCount >= maxParticipants)
            return false;

        await using var updateCommand = connection.CreateCommand();
        updateCommand.CommandText =
            "UPDATE research.h3_room_slots SET current_count = current_count + 1 WHERE id = @id";
        updateCommand.Parameters.AddWithValue("id", ResourceId);

        await updateCommand.ExecuteNonQueryAsync(ct);

        // UPDATE ... SET x = x + 1 сам собою в Postgres атомарний (рядковий
        // лок) - лічильник ніколи не "губить" інкременти в буквальному сенсі.
        // Але це НЕ рятує від overbooking: усі, хто пройшов застарілу
        // перевірку вище, однаково повернуть success=true, навіть якщо
        // реальних вільних місць уже нема.
        return true;
    }
}
