using System.Text.Json;
using StackExchange.Redis;

namespace QuizArena.ConsistencyTest.Strategies;

// 4-та рука H3 - НЕ ще одна абстрактна альтернатива поруч із трьома вище,
// а буквальне відтворення того, що ЗАРАЗ реально ходить у проді для
// GameRoom: QuizArena.Persistence.Redis.GameRoomStore.SaveAsync (Lua CAS
// проти Version-поля в JSON-знімку) огорнутий у
// QuizArena.Application.Common.OptimisticConcurrency.ExecuteAsync
// (read -> mutate в C# -> спроба CAS-запису, retry з jitter при конфлікті).
// Змерджено в 42f7e21 (compare-and-swap GameRoomStore.SaveAsync) і 711c044
// (усі мутації кімнати проходять через OptimisticConcurrency).
//
// RedisAtomicJoinStrategy вище навмисно спрощена (голий INCR-CAS на
// лічильнику, без версійного JSON-знімка і без app-рівня retry) - вона добре
// ізолює "чи рятує сам факт атомарності на storage-рівні". Ця стратегія
// натомість дає відповідь на інше питання, яке насправді цікавить журі:
// "чи те, що ми ЗАПРАВДІ відправили в прод, справляється з contention не
// гірше за альтернативи, які розглядали?".
public sealed class ProductionHybridJoinStrategy(IConnectionMultiplexer redis) : IJoinStrategy
{
    // Той самий ліміт, що й OptimisticConcurrency.MaxAttempts у проді - якщо
    // там колись зміниться, звір і тут, інакше порівняння перестає бути чесним.
    private const int MaxAttempts = 8;

    // Той самий Lua-скрипт, що й GameRoomStore.CompareAndSwapScript (GET,
    // decode JSON, звірка Version, SET лише при збігу) - тут без 'EX' TTL,
    // бо в межах одного прогону H3 час життя ключа не має значення.
    private static readonly LuaScript CompareAndSwapScript = LuaScript.Prepare(
        """
        local current = redis.call('GET', @key)
        local expectedVersion = tonumber(@expectedVersion)

        if not current then
            return 0
        end

        local ok, decoded = pcall(cjson.decode, current)
        if not ok or tonumber(decoded['Version']) ~= expectedVersion then
            return 0
        end

        redis.call('SET', @key, @newValue)
        return 1
        """);

    private const string Key = "h3:roomslot:a4";

    private IDatabase Database => redis.GetDatabase();

    public JoinStrategyKind Kind => JoinStrategyKind.ProductionHybrid;

    public async Task ResetAsync(int availableSlots, CancellationToken ct = default)
    {
        // На відміну від RedisAtomicJoinStrategy вище, maxParticipants тут
        // НЕ зберігається в окремому полі стратегії - він частина самого
        // JSON-знімка в Redis (SlotSnapshot.MaxParticipants), так само, як
        // GameRoom.Participants.Count у проді читається з того самого
        // знімка, що і решта стану кімнати, а не з окремого лічильника.
        //
        // Version стартує з 1, а не з 0: у проді Version=0 має особливе
        // значення "запису для цього ключа ще не існує" (перший SaveAsync
        // щойно створеної кімнати - гілка "insert-only" в GameRoomStore.
        // CompareAndSwapScript, яку ця стратегія свідомо спрощує, див.
        // коментар над CompareAndSwapScript вище). H3 перевіряє contention
        // на ВЖЕ існуючій кімнаті (concurrent join, не concurrent create),
        // тому ResetAsync одразу ставить кімнату в стан "після першого
        // збереження" - так само, як SubmitAnswer/JoinGameRoom у реальному
        // сценарії ніколи не зачіпають гілку "insert".
        var initial = JsonSerializer.Serialize(new SlotSnapshot(0, availableSlots, 1));
        await Database.StringSetAsync(Key, initial);
    }

    public async Task<bool> TryJoinAsync(CancellationToken ct = default)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var json = await Database.StringGetAsync(Key);

            if (json.IsNullOrEmpty)
                return false; // ResetAsync мав відпрацювати перед прогоном - це не гонка, а помилка сетапу

            var snapshot = JsonSerializer.Deserialize<SlotSnapshot>((string)json!)!;

            // Перевірка капасіті на щойно зчитаному значенні - так само, як
            // MutateAsync всередині OptimisticConcurrency.ExecuteAsync у проді:
            // capacity-логіка живе в C#, версійність рятує лише від запису
            // поверх чужої зміни, а не замінює бізнес-перевірку.
            if (snapshot.CurrentCount >= snapshot.MaxParticipants)
                return false;

            var next = snapshot with { CurrentCount = snapshot.CurrentCount + 1, Version = snapshot.Version + 1 };
            var newValue = JsonSerializer.Serialize(next);

            var result = await Database.ScriptEvaluateAsync(CompareAndSwapScript, new
            {
                key = (RedisKey)Key,
                expectedVersion = snapshot.Version,
                newValue
            });

            if ((long)result == 1)
                return true;

            // CAS відхилив запис - хтось інший встиг оновити ключ між нашим
            // GET і SET. Точно той самий jittered backoff, що і
            // OptimisticConcurrency.ExecuteAsync (Random.Shared.Next(10, 30)
            // * attempt) - щоб усі повторні спроби не влучали в один і той
            // самий момент і не влаштовували thundering herd.
            await Task.Delay(Random.Shared.Next(10, 30) * attempt, ct);
        }

        // Вичерпали MaxAttempts - той самий Error.Conflict("GameRoom.ConcurrencyConflict"),
        // що повертає прод, коли кімната мінялась занадто багато разів підряд.
        return false;
    }

    private sealed record SlotSnapshot(int CurrentCount, int MaxParticipants, int Version);
}