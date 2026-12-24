using StackExchange.Redis;

namespace QuizArena.ConsistencyTest.Strategies;

// Redis Lua-скрипт: перевірка й інкремент в ОДНІЙ атомарній команді EVAL -
// на відміну від двох Postgres-стратегій, тут узагалі немає read-then-write
// вікна гонки в принципі (не "вікно закрито версією", а вікна нема зовсім).
public sealed class RedisAtomicJoinStrategy(IConnectionMultiplexer redis) : IJoinStrategy
{
    // Викликаємо через простий ScriptEvaluateAsync(string,...),
    // як прямо вказано в завданні - без LuaScript.Prepare()/EVALSHA-кешування:
    // скрипт на 10 рядків Redis компілює мікросекунди, це на порядки менше за
    // мережевий round-trip до контейнера, тож ускладнення заради кешування тут
    // не окупається.
    private const string LuaScript = """
        local current = redis.call('GET', KEYS[1])
        if current == false then current = 0 else current = tonumber(current) end
        local max = tonumber(ARGV[1])
        if current < max then
            redis.call('INCR', KEYS[1])
            return 1
        else
            return 0
        end
        """;

    // Окремий namespace ключів - ізольовано від "gameroom:*", якими прод-код
    // (GameRoomStore) вже користується в тому самому Redis-інстансі.
    private const string Key = "h3:roomslot:a3";

    private int _maxParticipants;

    private IDatabase Database => redis.GetDatabase();

    public JoinStrategyKind Kind => JoinStrategyKind.RedisAtomicLua;

    public Task ResetAsync(int availableSlots, CancellationToken ct = default)
    {
        _maxParticipants = availableSlots;
        return Database.StringSetAsync(Key, 0);
    }

    public async Task<bool> TryJoinAsync(CancellationToken ct = default)
    {
        var result = await Database.ScriptEvaluateAsync(
            LuaScript,
            keys: [Key],
            values: [_maxParticipants]);

        return (int)result == 1;
    }
}
