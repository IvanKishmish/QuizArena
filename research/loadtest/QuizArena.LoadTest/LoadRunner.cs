namespace QuizArena.LoadTest;

public sealed class LoadRunner
{
    // GameRoom.MaxParticipants у продовому домені = 100 - реальний бізнес-ліміт кімнати
    // (Kahoot-подібний клас), який ми свідомо НЕ чіпаємо. Замість однієї кімнати на N
    // учасників (що завжди впиралось би в "GameRoom.RoomFull" вже на 101-му) розкидаємо
    // учасників по кількох кімнатах, кожна ≤ 100. Це і реалістичніший патерн використання
    // (багато паралельних класів), і те, що тепер саме перевіряє H2: чи backplane коректно
    // розводить БАГАТО окремих трансляцій (кожна - своя SignalR-група/Redis pub/sub канал)
    // по 3 інстансах одночасно, а не одну гігантську групу.
    private const int MaxRoomCapacity = 100;

    public async Task<DeliveryScenarioResult> RunDeliveryAsync(
        int connectionCount,
        string scenarioName,
        int instanceCount,
        bool backplaneEnabled,
        CancellationToken ct = default)
    {
        if (instanceCount is < 1 or > 3)
            throw new ArgumentOutOfRangeException(nameof(instanceCount), "Delivery validation supports 1 to 3 instances.");

        // Direct host ports pin each SignalR connection to a known server. Going
        // through nginx would make a passing run inconclusive because all clients
        // could land on the same instance.
        const string bootstrapUrl = "http://localhost:5000";
        using var httpClient = new HttpClient { BaseAddress = new Uri(bootstrapUrl) };
        using var bootstrapper = new RoomBootstrapper(httpClient);
        var (hostAccessToken, quizSetId) = await bootstrapper.CreateHostWithQuizSetAsync(ct);
        var questionId = await bootstrapper.AddQuestionAsync(quizSetId, ct);

        var roomCount = (int)Math.Ceiling(connectionCount / (double)MaxRoomCapacity);
        var rooms = new string[roomCount];
        for (var r = 0; r < roomCount; r++)
            rooms[r] = await bootstrapper.CreateRoomAsync(quizSetId, ct);

        var participantRoomIndex = Enumerable.Range(0, connectionCount)
            .Select(i => i / MaxRoomCapacity)
            .ToArray();
        var participantIds = new Guid[connectionCount];
        var participantTokens = new string[connectionCount];

        for (var offset = 0; offset < connectionCount; offset += MaxRoomCapacity)
        {
            var size = Math.Min(MaxRoomCapacity, connectionCount - offset);
            var joins = Enumerable.Range(offset, size)
                .Select(i => bootstrapper.JoinAsync(rooms[participantRoomIndex[i]], $"Player{i}", ct));
            var joined = await Task.WhenAll(joins);
            for (var j = 0; j < size; j++)
            {
                participantIds[offset + j] = joined[j].ParticipantId;
                participantTokens[offset + j] = joined[j].ParticipantToken;
            }
        }

        foreach (var room in rooms)
            await bootstrapper.StartGameAsync(room, ct);
        await bootstrapper.AdvanceQuestionsAsync(bootstrapUrl, hostAccessToken, rooms, ct);

        var clients = Enumerable.Range(0, connectionCount)
            .Select(i => new LoadClient(GetInstanceBaseUrl(i % instanceCount)))
            .ToArray();
        try
        {
            const int batchSize = 50;
            for (var offset = 0; offset < connectionCount; offset += batchSize)
            {
                var size = Math.Min(batchSize, connectionCount - offset);
                await Task.WhenAll(Enumerable.Range(offset, size).Select(i =>
                    clients[i].ConnectAndJoinAsync(
                        rooms[participantRoomIndex[i]], participantIds[i], participantTokens[i], ct)));
                if (offset + batchSize < connectionCount)
                    await Task.Delay(500, ct);
            }

            // First collect per-submission accept/reject outcomes. The hub's
            // AnswerResult/Error events distinguish a successful mutation from
            // an invocation that merely returned without throwing.
            // Serialize answer mutations within each room. GameRoom is a shared
            // aggregate, so firing up to 100 SubmitAnswer commands against the
            // same room at once mostly measures optimistic-concurrency conflicts
            // rather than SignalR delivery. Different rooms can still progress
            // concurrently, and clients within each room remain distributed
            // across the selected WebAPI instances.
            var outcomes = new SubmissionOutcome[connectionCount];
            await Task.WhenAll(Enumerable.Range(0, roomCount).Select(async roomIndex =>
            {
                var firstClient = roomIndex * MaxRoomCapacity;
                var lastClient = Math.Min(firstClient + MaxRoomCapacity, connectionCount);
                for (var i = firstClient; i < lastClient; i++)
                {
                    try
                    {
                        var accepted = await clients[i].SubmitAnswerAndGetOutcomeAsync(
                            rooms[roomIndex], participantIds[i], questionId, [0], ct);
                        outcomes[i] = new SubmissionOutcome(i, accepted, false);
                    }
                    catch (Exception ex) when (ex is TimeoutException or OperationCanceledException
                                               or Microsoft.AspNetCore.SignalR.HubException
                                               or HttpRequestException)
                    {
                        Console.WriteLine($"  [submission-error] participant {participantIds[i]}: {ex.GetType().Name}");
                        outcomes[i] = new SubmissionOutcome(i, false, true);
                    }
                }
            }));

            var acceptedByRoom = new int[roomCount];
            foreach (var outcome in outcomes.Where(o => o.Accepted))
                acceptedByRoom[participantRoomIndex[outcome.ClientIndex]]++;

            var receivedByClient = new int[connectionCount];
            await Task.WhenAll(Enumerable.Range(0, connectionCount).Select(async i =>
            {
                var expected = acceptedByRoom[participantRoomIndex[i]];
                receivedByClient[i] = await clients[i].WaitForBroadcastCountAsync(
                    expected, TimeSpan.FromSeconds(15), ct);
            }));

            long expectedDeliveries = 0;
            for (var room = 0; room < roomCount; room++)
            {
                var clientsInRoom = Math.Min(MaxRoomCapacity, connectionCount - room * MaxRoomCapacity);
                expectedDeliveries += (long)acceptedByRoom[room] * clientsInRoom;
            }

            var receivedDeliveries = receivedByClient.Sum(x => (long)x);
            var clientsMeetingExpected = Enumerable.Range(0, connectionCount)
                .Count(i => receivedByClient[i] == acceptedByRoom[participantRoomIndex[i]]);

            return new DeliveryScenarioResult(
                DateTimeOffset.UtcNow,
                scenarioName,
                instanceCount,
                backplaneEnabled,
                connectionCount,
                outcomes.Count(o => o.Accepted),
                outcomes.Count(o => !o.Accepted && !o.InfrastructureError),
                outcomes.Count(o => o.InfrastructureError),
                expectedDeliveries,
                receivedDeliveries,
                expectedDeliveries - receivedDeliveries,
                clientsMeetingExpected,
                connectionCount);
        }
        finally
        {
            await Task.WhenAll(clients.Select(c => c.DisposeAsync().AsTask()));
        }
    }

    private sealed record SubmissionOutcome(int ClientIndex, bool Accepted, bool InfrastructureError);

    private static string GetInstanceBaseUrl(int instanceIndex) => instanceIndex switch
    {
        0 => "http://localhost:5000",
        1 => "http://localhost:5002",
        2 => "http://localhost:5003",
        _ => throw new ArgumentOutOfRangeException(nameof(instanceIndex))
    };

    public async Task<ScenarioResult> RunAsync(
        string baseUrl,
        int connectionCount,
        string scenarioName,
        int instanceCount,
        bool backplaneEnabled,
        CancellationToken ct = default)
    {
        using var httpClient = new HttpClient { BaseAddress = new Uri(baseUrl) };
        using var bootstrapper = new RoomBootstrapper(httpClient);

        var (hostAccessToken, quizSetId) = await bootstrapper.CreateHostWithQuizSetAsync(ct);
        var questionId = await bootstrapper.AddQuestionAsync(quizSetId, ct);

        var roomCount = (int)Math.Ceiling(connectionCount / (double)MaxRoomCapacity);
        var rooms = new string[roomCount];
        for (var r = 0; r < roomCount; r++)
            rooms[r] = await bootstrapper.CreateRoomAsync(quizSetId, ct);

        // participantRoomIndex[i] - індекс кімнати (в rooms), до якої належить i-й учасник.
        // Кімнати заповнюються послідовними блоками по MaxRoomCapacity, а не round-robin,
        // щоб останній, неповний блок був єдиним винятком (замість того, щоб "недобір"
        // розмазувався по всіх кімнатах).
        var participantRoomIndex = new int[connectionCount];
        for (var i = 0; i < connectionCount; i++)
            participantRoomIndex[i] = i / MaxRoomCapacity;

        // Join пачками по MaxRoomCapacity: кожна пачка одночасних запитів тепер б'є
        // в РІЗНІ Redis-документи (різні кімнати), а не в один спільний, як було раніше -
        // це вже сильно знижує OCC-контеншн саме тим, що кімнат багато. Пачки все одно
        // лишаємо (а не єдиний Task.WhenAll на всі N), щоб не створювати зайвого сплеску
        // одночасних HTTP-з'єднань на клієнті незалежно від того, скільки кімнат.
        const int joinBatchSize = 100;
        const int joinBatchDelayMs = 100;

        var participantIds = new Guid[connectionCount];
        var participantTokens = new string[connectionCount];
        for (var offset = 0; offset < connectionCount; offset += joinBatchSize)
        {
            var currentBatchSize = Math.Min(joinBatchSize, connectionCount - offset);
            var batchTasks = Enumerable.Range(offset, currentBatchSize)
                .Select(i => bootstrapper.JoinAsync(rooms[participantRoomIndex[i]], $"Player{i}", ct));

            var batchResults = await Task.WhenAll(batchTasks);
            for (var j = 0; j < currentBatchSize; j++)
            {
                participantIds[offset + j] = batchResults[j].ParticipantId;
                participantTokens[offset + j] = batchResults[j].ParticipantToken;
            }

            if (offset + joinBatchSize < connectionCount)
                await Task.Delay(joinBatchDelayMs, ct);
        }

        // Стартуємо кожну кімнату (легкий HTTP-виклик), а питання активуємо ОДНИМ
        // спільним host-з'єднанням для всіх кімнат разом - див. AdvanceQuestionsAsync.
        foreach (var roomCode in rooms)
            await bootstrapper.StartGameAsync(roomCode, ct);

        await bootstrapper.AdvanceQuestionsAsync(baseUrl, hostAccessToken, rooms, ct);

        var clients = new LoadClient[connectionCount];
        for (var i = 0; i < connectionCount; i++)
            clients[i] = new LoadClient(baseUrl);

        try
        {
            const int batchSize = 50;
            const int delayBetweenBatchesMs = 500;

            for (var offset = 0; offset < connectionCount; offset += batchSize)
            {
                var currentBatchSize = Math.Min(batchSize, connectionCount - offset);

                Console.WriteLine($"  Connecting batch {offset}-{offset + currentBatchSize}...");

                var batchConnectTasks = Enumerable.Range(offset, currentBatchSize)
                    .Select(i => clients[i].ConnectAndJoinAsync(
                        rooms[participantRoomIndex[i]], participantIds[i], participantTokens[i], ct));

                await Task.WhenAll(batchConnectTasks);

                if (offset + batchSize < connectionCount)
                    await Task.Delay(delayBetweenBatchesMs, ct);
            }

            // Кожен клієнт: почати слухати -> відправити свою відповідь -> виміряти latency
            // до першого прильоту broadcast У СВОЇЙ кімнаті. Обгорнуто в try/catch на клієнта -
            // один впалий/timeout-нутий клієнт не має обвалити весь прогін, це просто "dropped".
            var measurementTasks = Enumerable.Range(0, connectionCount)
                .Select(i => MeasureOneClientAsync(
                    clients[i], rooms[participantRoomIndex[i]], participantIds[i], questionId, ct));

            var latencies = await Task.WhenAll(measurementTasks);

            return BuildScenarioResult(scenarioName, instanceCount, backplaneEnabled, connectionCount, latencies);
        }
        finally
        {
            // Прибираємо з'єднання незалежно від того, як завершився прогін -
            // інакше при кожному запуску назбирюватимуться "завислі" WebSocket-и на сервері
            await Task.WhenAll(clients.Select(c => c.DisposeAsync().AsTask()));
        }
    }

    private static async Task<TimeSpan?> MeasureOneClientAsync(
        LoadClient client, string roomCode, Guid participantId, Guid questionId, CancellationToken ct)
    {
        try
        {
            var latencyTask = client.AwaitBroadcastAsync(ct);
            await client.SubmitAnswerAsync(roomCode, participantId, questionId, [0], ct);
            return await latencyTask;
        }
        catch (Exception ex) when (ex is TimeoutException or Microsoft.AspNetCore.SignalR.HubException)
        {
            // Провал одного клієнта - очікуваний і цінний результат під навантаженням,
            // а не помилка інструменту. Друкуємо, щоб бачити прогрес у консолі, і рахуємо
            // як "dropped" далі в BuildScenarioResult.
            Console.WriteLine($"  [dropped] participant {participantId}: {ex.GetType().Name} - {ex.Message}");
            return null;
        }
    }

    private static ScenarioResult BuildScenarioResult(
        string scenarioName, int instanceCount, bool backplaneEnabled, int connectionCount, TimeSpan?[] results)
    {
        var successful = results
            .Where(r => r.HasValue)
            .Select(r => r!.Value.TotalMilliseconds)
            .Order()
            .ToArray();

        var dropped = results.Length - successful.Length;

        return new ScenarioResult(
            ScenarioName: scenarioName,
            InstanceCount: instanceCount,
            BackplaneEnabled: backplaneEnabled,
            ConnectionCount: connectionCount,
            P50Ms: Percentile(successful, 0.50),
            P95Ms: Percentile(successful, 0.95),
            P99Ms: Percentile(successful, 0.99),
            MeanMs: successful.Length > 0 ? successful.Average() : 0,
            SuccessCount: successful.Length,
            DroppedCount: dropped,
            RunAtUtc: DateTimeOffset.UtcNow);
    }

    private static double Percentile(double[] sortedValues, double percentile)
    {
        if (sortedValues.Length == 0)
            return 0;

        // Найпростіший коректний метод "nearest-rank": округлюємо позицію вгору,
        // щоб p99 на маленьких вибірках (наприклад, 10 значень) не давав 0-й індекс
        var index = (int)Math.Ceiling(percentile * sortedValues.Length) - 1;
        index = Math.Clamp(index, 0, sortedValues.Length - 1);

        return sortedValues[index];
    }
}
