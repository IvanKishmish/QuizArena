using QuizArena.LoadTest;

var mode = args.Length > 0 ? args[0] : "smoke";
const string baseUrl = "http://localhost:5001"; // порт nginx для cluster-профілю

switch (mode)
{
    case "smoke":
        await RunSmokeTestAsync();
        break;
    case "load":
        await RunLoadTestAsync(args);
        break;
    case "matrix":
        await RunMatrixAsync(args);
        break;
    case "delivery":
        await RunDeliveryTestAsync(args);
        break;
    case "delivery-matrix":
        await RunDeliveryMatrixAsync(args);
        break;
    default:
        Console.WriteLine($"Unknown mode: {mode}");
        break;
}

async Task RunDeliveryTestAsync(string[] cliArgs)
{
    var options = ParseOptions(cliArgs);
    var connections = int.Parse(options.GetValueOrDefault("connections", "2"));
    var scenario = options.GetValueOrDefault("scenario", "cluster-backplane");
    var instances = int.Parse(options.GetValueOrDefault("instances", "3"));
    var backplane = bool.Parse(options.GetValueOrDefault("backplane", "true"));
    var repeats = int.Parse(options.GetValueOrDefault("repeats", "1"));
    var runner = new LoadRunner();
    var csvPath = GetResearchResultPath("h2_delivery_results.csv");

    Console.WriteLine($"=== H2 delivery count: {scenario} (N={connections}, repeats={repeats}) ===");
    for (var repeat = 1; repeat <= repeats; repeat++)
    {
        var result = await runner.RunDeliveryAsync(connections, scenario, instances, backplane);
        Console.WriteLine(
            $"  accepted={result.AcceptedSubmissions}/{connections}, " +
            $"deliveries={result.ReceivedDeliveries}/{result.ExpectedDeliveries}, " +
            $"missing={result.MissingDeliveries}, clients-complete=" +
            $"{result.ClientsMeetingExpected}/{result.ClientsMeasured}, " +
            $"rejected-or-errored={result.RejectedOrErroredSubmissions}, infra={result.InfrastructureErrors}");
        DeliveryCsvResultWriter.AppendResult(csvPath, result);
    }

    Console.WriteLine($"Appended delivery results to {Path.GetFullPath(csvPath)}");
}

async Task RunDeliveryMatrixAsync(string[] cliArgs)
{
    var options = ParseOptions(cliArgs);
    var scenario = options.GetValueOrDefault("scenario", "cluster-backplane");
    var instances = int.Parse(options.GetValueOrDefault("instances", "3"));
    var backplane = bool.Parse(options.GetValueOrDefault("backplane", "true"));
    var repeats = int.Parse(options.GetValueOrDefault("repeats", "3"));
    var grid = options.GetValueOrDefault("connections", "50,500,1000,1500,1800,1900,2000")
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(int.Parse)
        .ToArray();
    var runner = new LoadRunner();
    var csvPath = GetResearchResultPath("h2_delivery_results.csv");

    Console.WriteLine(
        $"=== H2 delivery matrix: scenario={scenario}, instances={instances}, backplane={backplane}, repeats={repeats} ===");
    foreach (var connections in grid)
    {
        for (var repeat = 1; repeat <= repeats; repeat++)
        {
            Console.WriteLine($"--- N={connections} rep={repeat}/{repeats} ---");
            var label = $"{scenario}-{connections}";
            var result = await runner.RunDeliveryAsync(connections, label, instances, backplane);
            Console.WriteLine(
                $"  accepted={result.AcceptedSubmissions}/{connections}, " +
                $"deliveries={result.ReceivedDeliveries}/{result.ExpectedDeliveries}, " +
                $"missing={result.MissingDeliveries}, clients-complete=" +
                $"{result.ClientsMeetingExpected}/{result.ClientsMeasured}, " +
                $"rejected-or-errored={result.RejectedOrErroredSubmissions}, infra={result.InfrastructureErrors}");
            DeliveryCsvResultWriter.AppendResult(csvPath, result);
        }
    }

    Console.WriteLine($"Appended delivery results to {Path.GetFullPath(csvPath)}");
}

string GetResearchResultPath(string fileName)
{
    var directory = new DirectoryInfo(AppContext.BaseDirectory);
    while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "compose.yaml")))
        directory = directory.Parent;

    if (directory is null)
        throw new DirectoryNotFoundException("Could not locate QuizArena repository root (compose.yaml not found).");

    var resultsDirectory = Path.Combine(directory.FullName, "research", "results");
    Directory.CreateDirectory(resultsDirectory);
    return Path.Combine(resultsDirectory, fileName);
}

async Task RunLoadTestAsync(string[] cliArgs)
{
    // Дуже простий парсинг прапорців виду --connections 500 --scenario cluster-backplane
    // --instances 3 --backplane true --repeats 5
    var options = ParseOptions(cliArgs);

    var connections = int.Parse(options.GetValueOrDefault("connections", "50"));
    var scenario = options.GetValueOrDefault("scenario", "unnamed");
    var instances = int.Parse(options.GetValueOrDefault("instances", "3"));
    var backplane = bool.Parse(options.GetValueOrDefault("backplane", "true"));
    var repeats = int.Parse(options.GetValueOrDefault("repeats", "1"));

    Console.WriteLine($"=== H2 Load Test: {scenario} (N={connections}, repeats={repeats}) ===");

    var runner = new LoadRunner();
    var csvPath = Path.Combine("..", "..", "results", "h2_results.csv");

    for (var repeat = 1; repeat <= repeats; repeat++)
    {
        if (repeats > 1)
            Console.WriteLine($"--- rep={repeat}/{repeats} ---");

        var result = await runner.RunAsync(baseUrl, connections, scenario, instances, backplane);

        Console.WriteLine(
            $"  p50={result.P50Ms:F1}ms p95={result.P95Ms:F1}ms p99={result.P99Ms:F1}ms " +
            $"success={result.SuccessCount} dropped={result.DroppedCount}");

        CsvResultWriter.AppendResult(csvPath, result);
    }

    Console.WriteLine($"Appended results to {Path.GetFullPath(csvPath)}");
}

async Task RunMatrixAsync(string[] cliArgs)
{
    // h2_results.csv (ручні прогони) уже показує, що межа деградації "мигтить"
    // саме між 1800 і 2000 з'єднань: та сама точка сітки то проходить з
    // DroppedCount=0, то втрачає сотні з'єднань в іншому повторі. Ручний
    // одноразовий `load`-виклик на кожну точку не дає зрозуміти, чи це і є
    // сама межа, чи просто невдалий прогін - тому тут густіша сітка САМЕ в
    // цій зоні (а не 50/500/1000, які вже й так стабільно чисті) і кілька
    // повторів на кожну точку за один запуск, той самий підхід, що і в
    // H3 matrix-режимі.
    var options = ParseOptions(cliArgs);
    var scenario = options.GetValueOrDefault("scenario", "cluster-backplane");
    var instances = int.Parse(options.GetValueOrDefault("instances", "3"));
    var backplane = bool.Parse(options.GetValueOrDefault("backplane", "true"));
    var repeats = int.Parse(options.GetValueOrDefault("repeats", "10"));

    int[] connectionsGrid = [1700, 1800, 1850, 1900, 1950, 2000];

    var runner = new LoadRunner();
    var csvPath = Path.Combine("..", "..", "results", "h2_results.csv");

    Console.WriteLine(
        $"=== H2 Matrix: scenario={scenario}, instances={instances}, backplane={backplane}, repeats={repeats} ===");

    foreach (var connections in connectionsGrid)
    {
        for (var repeat = 1; repeat <= repeats; repeat++)
        {
            Console.WriteLine($"--- N={connections} rep={repeat}/{repeats} ---");

            // Той самий ScenarioName-конвент, що вже лежить у h2_results.csv
            // (напр. "cluster-backplane-1900") - нові рядки дописуються в той
            // самий файл і одразу підхоплюються будь-яким аналізом/графіком,
            // побудованим на старих даних.
            var scenarioLabel = $"{scenario}-{connections}";
            var result = await runner.RunAsync(baseUrl, connections, scenarioLabel, instances, backplane);

            Console.WriteLine(
                $"  p50={result.P50Ms:F1}ms p95={result.P95Ms:F1}ms p99={result.P99Ms:F1}ms " +
                $"success={result.SuccessCount} dropped={result.DroppedCount}");

            CsvResultWriter.AppendResult(csvPath, result);
        }
    }

    Console.WriteLine($"Appended results to {Path.GetFullPath(csvPath)}");
}

Dictionary<string, string> ParseOptions(string[] cliArgs)
{
    var result = new Dictionary<string, string>();

    for (var i = 1; i < cliArgs.Length - 1; i += 2)
    {
        if (cliArgs[i].StartsWith("--"))
            result[cliArgs[i][2..]] = cliArgs[i + 1];
    }

    return result;
}

async Task RunSmokeTestAsync()
{
    Console.WriteLine("=== H2 Smoke Test ===");

    using var httpClient = new HttpClient { BaseAddress = new Uri(baseUrl) };
    using var bootstrapper = new RoomBootstrapper(httpClient);

    // 1-2. Хост + quiz set
    var (hostAccessToken, quizSetId) = await bootstrapper.CreateHostWithQuizSetAsync();
    Console.WriteLine($"Quiz set created: {quizSetId}");

    // 3. Питання
    var questionId = await bootstrapper.AddQuestionAsync(quizSetId);
    Console.WriteLine($"Question created: {questionId}");

    // 4. Кімната
    var roomCode = await bootstrapper.CreateRoomAsync(quizSetId);
    Console.WriteLine($"Room created: {roomCode}");

    // 5. Два учасники
    var (senderId, senderToken) = await bootstrapper.JoinAsync(roomCode, "Sender");
    var (listenerId, listenerToken) = await bootstrapper.JoinAsync(roomCode, "Listener");
    Console.WriteLine($"Participants joined: sender={senderId}, listener={listenerId}");

    // 6. Старт гри + активація першого питання від імені хоста.
    // Без другого виклику CurrentQuestionIndex лишається -1, і SubmitAnswer
    // нижче завжди впаде з "Question.NotCurrent" (додано в 711c044).
    await bootstrapper.StartGameAsync(roomCode);
    await bootstrapper.AdvanceQuestionsAsync(baseUrl, hostAccessToken, [roomCode]);
    Console.WriteLine("Game started, first question active.");

    // 7. Два SignalR-клієнти
    await using var sender = new LoadClient(baseUrl);
    await using var listener = new LoadClient(baseUrl);

    await sender.ConnectAndJoinAsync(roomCode, senderId, senderToken);
    await listener.ConnectAndJoinAsync(roomCode, listenerId, listenerToken);
    Console.WriteLine("Both clients connected and joined the room group.");

    // 8. Паралельно: listener починає чекати ОДНОЧАСНО з тим, як sender відправляє.
    // Це критично: якщо зробити послідовно (спочатку await sender.SubmitAnswerAsync(),
    // а ПОТІМ await listener.AwaitBroadcastAsync()), можна пропустити подію — broadcast
    // долетить ДО того, як listener взагалі почав слухати, і ти впреш у штучний timeout.
    var listenerTask = listener.AwaitBroadcastAsync();
    var senderTask = sender.SubmitAnswerAsync(roomCode, senderId, questionId, [0]);

    await Task.WhenAll(senderTask, listenerTask);

    var latency = listenerTask.Result;
    Console.WriteLine($"SUCCESS. Broadcast latency: {latency.TotalMilliseconds:F1} ms");
}
