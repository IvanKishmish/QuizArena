using Npgsql;

namespace QuizArena.ConsistencyTest.Strategies;

// PostgreSQL Optimistic Concurrency Control: версійний стовпець + UPDATE ...
// WHERE version = @expected. За замовчуванням - чесна відмова при конфлікті,
// БЕЗ retry (так домовлено в ТЗ: retry-цикл ускладнює чистоту виміру latency
// і не входить в обсяг H3).
public sealed class PostgresOptimisticJoinStrategy(NpgsqlDataSource dataSource) : IJoinStrategy
{
    // Той самий стиль ізоляції, що й у NaiveJoinStrategy, але окремий рядок -
    // щоб дві Postgres-стратегії не заважали одна одній, якщо колись
    // запускатимуться паралельно (зараз - послідовно, але дешевше
    // ізолювати одразу).
    private static readonly Guid ResourceId = Guid.Parse("00000000-0000-0000-0000-0000000000a2");

    public JoinStrategyKind Kind => JoinStrategyKind.PostgresOptimistic;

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
        int expectedVersion;

        await using (var selectCommand = connection.CreateCommand())
        {
            selectCommand.CommandText =
                "SELECT current_count, max_participants, version FROM research.h3_room_slots WHERE id = @id";
            selectCommand.Parameters.AddWithValue("id", ResourceId);

            await using var reader = await selectCommand.ExecuteReaderAsync(ct);
            await reader.ReadAsync(ct);
            currentCount = reader.GetInt32(0);
            maxParticipants = reader.GetInt32(1);
            expectedVersion = reader.GetInt32(2);
        }

        if (currentCount >= maxParticipants)
            return false; // чесна відмова: місць не було вже на момент читання

        await using var updateCommand = connection.CreateCommand();
        updateCommand.CommandText = """
            UPDATE research.h3_room_slots
            SET current_count = current_count + 1, version = version + 1
            WHERE id = @id AND version = @expectedVersion
            """;
        updateCommand.Parameters.AddWithValue("id", ResourceId);
        updateCommand.Parameters.AddWithValue("expectedVersion", expectedVersion);

        var rowsAffected = await updateCommand.ExecuteNonQueryAsync(ct);

        // rowsAffected == 0 означає, що version між нашим SELECT і UPDATE вже
        // змінився - хтось інший встиг зайняти місце першим. Це і є конфлікт
        // версій: чесна відмова без retry, а не помилка інструменту. Головна
        // гарантія коректності: якщо version збігся, то наш SELECT був ще
        // свіжим у момент commit-у UPDATE, тобто перевірка "< max" вище була
        // валідною саме на момент запису - overbooking тут структурно
        // неможливий.
        return rowsAffected == 1;
    }
}
