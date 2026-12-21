using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using QuizArena.LoadTest.Contracts;

namespace QuizArena.LoadTest;

public sealed class RoomBootstrapper : IDisposable
{
    private readonly HttpClient _httpClient;

    // Один спільний "анонімний" клієнт (без Bearer-токена хоста) на ВЕСЬ бутстрап
    // однієї кімнати/repeat-у, а не новий HttpClient на кожен виклик JoinAsync.
    // Новий HttpClient на кожен запит - класична .NET-пастка: кожен using-диспоуз
    // закриває сокет, і той лягає в TIME_WAIT (типово кілька хвилин на Windows).
    // При 1700 учасниках на repeat це вичерпує ефемерні порти за 3-4 repeat-и -
    // звідси WSAENOBUFS (10055).
    private readonly HttpClient _anonymousClient;
    
    public RoomBootstrapper(HttpClient httpClient)
    {
        _httpClient = httpClient;
        _httpClient.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/json"));

        _anonymousClient = new HttpClient { BaseAddress = httpClient.BaseAddress };
        _anonymousClient.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/json"));
    }

    public void Dispose() => _anonymousClient.Dispose();
    
    public async Task<(string AccessToken, Guid QuizSetId)> CreateHostWithQuizSetAsync(CancellationToken ct = default)
    {
        var uniqueSuffix = Guid.NewGuid().ToString("N")[..8];
        var registerRequest = new RegisterRequest(
            $"loadtest_{uniqueSuffix}",
            $"loadtest_{uniqueSuffix}@test.local",
            $"LoadTest123!");

        var registerResponse = await _httpClient.PostAsJsonAsync("api/auth/register", registerRequest, ct);
        registerResponse.EnsureSuccessStatusCode();

        var auth = await registerResponse.Content.ReadFromJsonAsync<AuthResponse>(cancellationToken: ct)
                   ?? throw new InvalidOperationException("Register response body was empty.");

        _httpClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        var createQuizSetRequest = new CreateQuizSetRequest(
            $"LoadTest Quiz {uniqueSuffix}",
            "Auto-generated for H2 load testing");

        var quizSetResponse = await _httpClient.PostAsJsonAsync("api/quizsets", createQuizSetRequest, ct);
        quizSetResponse.EnsureSuccessStatusCode();

        var quizSetId = await quizSetResponse.Content.ReadFromJsonAsync<Guid>(cancellationToken: ct);

        return (auth.AccessToken, quizSetId);
    }
    
    public async Task<Guid> AddQuestionAsync(Guid quizSetId, CancellationToken ct = default)
    {
        var request = new AddQuestionRequest(
            Text: "What is the load-test question?",
            QuestionType: 0,
            TimeLimitSeconds: 30,
            Points: 100,
            Options:
            [
                new AnswerOptionDto("Correct answer", IsCorrect: true, OrderIndex: 0),
                new AnswerOptionDto("Wrong answer", IsCorrect: false, OrderIndex: 1)
            ]);

        var response = await _httpClient.PostAsJsonAsync($"api/quizsets/{quizSetId}/questions", request, ct);
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<Guid>(cancellationToken: ct);
    }

    public async Task<string> CreateRoomAsync(Guid quizSetId, CancellationToken ct = default)
    {
        var request = new CreateGameRoomRequest(quizSetId);

        var response = await _httpClient.PostAsJsonAsync("api/gamerooms", request, ct);
        response.EnsureSuccessStatusCode();

        // CreateGameRoomCommandHandler повертає "просто string" (roomCode),
        // тому читаємо тіло як string, а не як record
        var roomCode = await response.Content.ReadFromJsonAsync<string>(cancellationToken: ct);

        return roomCode ?? throw new InvalidOperationException("Room code response was empty.");
    }

    public async Task<(Guid ParticipantId, string ParticipantToken)> JoinAsync(
        string roomCode, string displayName, CancellationToken ct = default)
    {
        var request = new JoinGameRoomRequest(displayName);

        const int maxAttempts = 3;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var response = await _anonymousClient.PostAsJsonAsync($"api/gamerooms/{roomCode}/join", request, ct);

            if (response.StatusCode == HttpStatusCode.Conflict && attempt < maxAttempts)
            {
                // JoinGameRoomCommandHandler йде через OptimisticConcurrency.ExecuteAsync
                // (CAS-запис по версії в Redis) - навіть при join-пачках по 100 в межах
                // однієї кімнати поодинокі конфлікти лишаються можливими. API сам каже
                // "please try again" - тож ретраїмо на клієнті, а не валимо весь прогін.
                await Task.Delay(Random.Shared.Next(50, 150) * attempt, ct);
                continue;
            }

            response.EnsureSuccessStatusCode();

            var result = await response.Content.ReadFromJsonAsync<JoinGameRoomResponse>(cancellationToken: ct)
                         ?? throw new InvalidOperationException("Join response body was empty.");

            return (result.ParticipantId, result.ParticipantToken);
        }

        throw new InvalidOperationException($"Join failed for '{displayName}' after {maxAttempts} attempts due to persistent conflicts.");
    }

    public async Task StartGameAsync(string roomCode, CancellationToken ct = default)
    {
        // Тіла запиту немає, тіла відповіді немає (204 NoContent) —
        // PostAsync з content: null, а не PostAsJsonAsync
        var response = await _httpClient.PostAsync($"api/gamerooms/{roomCode}/start", content: null, ct);
        response.EnsureSuccessStatusCode();
    }

    public async Task AdvanceQuestionsAsync(
        string baseUrl, string hostAccessToken, IReadOnlyList<string> roomCodes, CancellationToken ct = default)
    {
        // ОДНЕ host-з'єднання на ВСІ кімнати цього repeat-у, а не одне на кожну кімнату.
        // Раніше тут відкривалось/закривалось окреме WebSocket-з'єднання на КОЖНУ з
        // ⌈N/100⌉ кімнат лише щоб один раз викликати NextQuestion - для N=1800 це ще
        // 18 зайвих connect/disconnect циклів на repeat, які накопичують TIME_WAIT
        // так само, як і "продові" WS учасників, але не є частиною того, що H2
        // фактично вимірює (broadcast-доставка), а лише службовим бутстрапом.
        // Start() лише переводить кімнату в InProgress і виставляє CurrentQuestionIndex = -1.
        // Активація конкретного питання - ОКРЕМА Hub-команда NextQuestion (GameHub.cs),
        // яку може викликати тільки хост: перевірка йде через JWT-claim на самому
        // SignalR-з'єднанні (IsRoomHostAsync), а не через HTTP. Одне автентифіковане
        // з'єднання може послідовно викликати NextQuestion для БАГАТЬОХ кімнат одного
        // й того самого хоста - нічого в GameHub цьому не заважає.
        await using var hostConnection = new HubConnectionBuilder()
            .WithUrl($"{baseUrl}/hubs/game", options =>
            {
                options.Transports = HttpTransportType.WebSockets;
                options.SkipNegotiation = true;
                options.AccessTokenProvider = () => Task.FromResult<string?>(hostAccessToken);
            })
            .Build();

        await hostConnection.StartAsync(ct);

        foreach (var roomCode in roomCodes)
            await hostConnection.InvokeAsync("NextQuestion", roomCode, ct);

        await hostConnection.StopAsync(ct);
    }
}