using Npgsql;

namespace QuizArena.ConsistencyTest.Infrastructure;

// H3 навмисно НЕ використовує AppDbContext/EF-міграції продакшн-схеми:
// GameRoom у реальному коді не має відображення в PostgreSQL, а піднімати повний EF-хост
// заради двох SQL-команд у консольному дослідницькому інструменті - зайва
// вага. Тому окрема, ізольована схема "research", піднята сирим ADO.NET -
// так само, як і сирі SQL-приклади в самому ТЗ.
public static class PostgresSchemaBootstrapper
{
    public static async Task EnsureCreatedAsync(NpgsqlDataSource dataSource, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = connection.CreateCommand();

        command.CommandText = """
            CREATE SCHEMA IF NOT EXISTS research;

            CREATE TABLE IF NOT EXISTS research.h3_room_slots (
                id uuid PRIMARY KEY,
                max_participants integer NOT NULL,
                current_count integer NOT NULL,
                version integer NOT NULL
            );
            """;

        await command.ExecuteNonQueryAsync(ct);
    }
}
