using DotNetEnv;
using Npgsql;
using StackExchange.Redis;
using QuizArena.ConsistencyTest;
using QuizArena.ConsistencyTest.Infrastructure;
using QuizArena.ConsistencyTest.Strategies;

// Мінімум для найбільшої точки сітки (1000) + запас, щоб System.Threading.Barrier
// не морив голодом ThreadPool - той самий "ThreadPool cold start" урок з H2:
// без цього перші прогони кожної серії будуть аномально повільними, бо пул
// нарощується консервативно, а Barrier.SignalAndWait синхронно блокує потік,
// поки не прийдуть усі учасники. Мусить стояти ДО створення будь-яких задач.
ThreadPool.SetMinThreads(1100, 1100);

// TraversePath() йде вгору від поточної робочої
// директорії (за dotnet run це буде тека проєкту), поки не знайде .env - а він
// лежить у корені репозиторію, на кілька рівнів вище. Якщо .env не знайдено -
// не валимо інструмент, просто йдемо далі з дефолтними значеннями нижче.
Env.TraversePath().Load();

var pgConnectionString = Environment.GetEnvironmentVariable("ConnectionStrings__DB_CONNECTION_STRING")
    ?? throw new InvalidOperationException("DB_CONNECTION_STRING not found.");
    // Maximum Pool Size підняли з дефолтних ~100 - інакше на точці сітки 1000
    // більшість спроб не побачать реальної одночасності, а просто чекатимуть
    // у черзі пулу. Якщо і цього не вистачить - див. research/consistency/README.md
    // про max_connections самого Postgres-сервера (те саме, що TIME_WAIT у H2:
    // межа тестового середовища, а не механізму захисту).

var redisConnectionString =
    Environment.GetEnvironmentVariable("Redis__ConnectionString")
    ?? throw new InvalidOperationException("Redis connection string not found.");

await using var dataSource = NpgsqlDataSource.Create(pgConnectionString);
await PostgresSchemaBootstrapper.EnsureCreatedAsync(dataSource);

await using var redis = await ConnectionMultiplexer.ConnectAsync(redisConnectionString);

IJoinStrategy[] strategies =
[
    new NaiveJoinStrategy(dataSource),
    new PostgresOptimisticJoinStrategy(dataSource),
    new RedisAtomicJoinStrategy(redis),
    new ProductionHybridJoinStrategy(redis),
];

var mode = args.Length > 0 ? args[0] : "smoke";

switch (mode)
{
    case "smoke":
        await RunSmokeAsync(strategies);
        break;
    case "matrix":
        await RunMatrixAsync(strategies, args);
        break;
    default:
        Console.WriteLine($"Unknown mode: {mode}. Use 'smoke' or 'matrix'.");
        break;
}

return;

async Task RunSmokeAsync(IJoinStrategy[] strategiesToRun)
{
    Console.WriteLine("=== H3 Smoke Test (AvailableSlots=5, ConcurrentAttempts=50) ===");

    var runner = new JoinContentionRunner();

    foreach (var strategy in strategiesToRun)
    {
        var result = await runner.RunAsync(concurrentAttempts: 50, availableSlots: 5, strategy);

        Console.WriteLine(
            $"{strategy.Kind,-20} success={result.SuccessCount,4} overbookedBy={result.OverbookedBy,3} " +
            $"avg={result.AvgLatencyMs,7:F2}ms p95={result.P95LatencyMs,7:F2}ms p99={result.P99LatencyMs,7:F2}ms");
    }

    Console.WriteLine();
    Console.WriteLine(
        "Очікування: Naive.OverbookedBy > 0, " +
        "PostgresOptimistic/RedisAtomicLua/ProductionHybrid.OverbookedBy == 0.");
    Console.WriteLine("Якщо Naive теж 0 - підніми ConcurrentAttempts у смоук-тесті, навантаження замале.");
}

async Task RunMatrixAsync(IJoinStrategy[] strategiesToRun, string[] cliArgs)
{
    var options = ParseOptions(cliArgs);
    var runLabel = options.GetValueOrDefault("label", "default");
    var repeats = int.Parse(options.GetValueOrDefault("repeats", "5"));

    int[] concurrentAttemptsGrid = [10, 50, 200, 1000];
    const int availableSlots = 5;

    var runner = new JoinContentionRunner();
    var csvPath = Path.Combine("..", "..", "results", "h3_results.csv");
    var latencyDetailCsvPath = Path.Combine("..", "..", "results", "h3_latency_detail_results.csv");

    Console.WriteLine($"=== H3 Matrix: label={runLabel}, repeats={repeats} ===");

    foreach (var strategy in strategiesToRun)
    {
        // Разовий незаписуваний прогрів на невеликій конкурентності - JIT,
        // перше відкриття з'єднань/пулу тощо. Свідомий вибір "прогрів перед
        // серією, а не відкидання першого запису матриці" (методологічний
        // урок з H2, обговорений у ТЗ) - так усі рядки в CSV однаково "теплі",
        // і не треба потім окремо позначати/фільтрувати перший прогін кожної
        // серії при аналізі.
        await runner.RunAsync(concurrentAttempts: 5, availableSlots: availableSlots, strategy);

        foreach (var concurrentAttempts in concurrentAttemptsGrid)
        {
            for (var repeat = 1; repeat <= repeats; repeat++)
            {
                var result = await runner.RunAsync(concurrentAttempts, availableSlots, strategy);

                Console.WriteLine(
                    $"[{strategy.Kind}] N={concurrentAttempts,4} rep={repeat}/{repeats} " +
                    $"success={result.SuccessCount,4} overbookedBy={result.OverbookedBy,3} " +
                    $"avg={result.AvgLatencyMs,7:F2}ms p95={result.P95LatencyMs,7:F2}ms p99={result.P99LatencyMs,7:F2}ms");

                var runAtUtc = DateTimeOffset.UtcNow;
                CsvResultWriter.AppendResult(csvPath, strategy.Kind, runLabel, result, runAtUtc);
                LatencyDetailCsvWriter.AppendResult(latencyDetailCsvPath, strategy.Kind, runLabel, result, runAtUtc);
            }
        }
    }

    Console.WriteLine($"Appended results to {Path.GetFullPath(csvPath)}");
    Console.WriteLine($"Appended outcome-conditioned latency results to {Path.GetFullPath(latencyDetailCsvPath)}");
}

Dictionary<string, string> ParseOptions(string[] cliArgs)
{
    // Той самий найпростіший парсер прапорців, що й у research/loadtest:
    // --label baseline --repeats 5
    var result = new Dictionary<string, string>();

    for (var i = 1; i < cliArgs.Length - 1; i += 2)
    {
        if (cliArgs[i].StartsWith("--"))
            result[cliArgs[i][2..]] = cliArgs[i + 1];
    }

    return result;
}
