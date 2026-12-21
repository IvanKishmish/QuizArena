using System.Diagnostics;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace QuizArena.LoadTest;

public sealed class LoadClient : IAsyncDisposable
{
    private readonly HubConnection _connection;
    private readonly SemaphoreSlim _broadcastSignal = new(0);
    private int _leaderboardUpdateCount;
    private TaskCompletionSource<bool>? _answerOutcome;

    // TaskCompletionSource БЕЗ generic-параметра - саме той overload, що нам треба.
    // Generic-версія (TaskCompletionSource<T>) потрібна, коли подія несе якесь ЗНАЧЕННЯ
    // (наприклад, результат обчислення). Тут подія несе тільки факт "щось сталося" -
    // нам не треба передавати жодне значення через TrySetResult, тому й generic не треба.
    private TaskCompletionSource? _pendingBroadcast;

    public LoadClient(string baseUrl)
    {
        _connection = new HubConnectionBuilder()
            .WithUrl($"{baseUrl}/hubs/game", options =>
            {
                options.Transports = HttpTransportType.WebSockets;
                options.SkipNegotiation = true;
            })
            .Build();

        // Реєструємо обробник ДО StartAsync - інакше є шанс прогавити
        // broadcast, що прилетів одразу після конекту.
        _connection.On<object>("LeaderboardUpdated", _ =>
        {
            Interlocked.Increment(ref _leaderboardUpdateCount);
            _broadcastSignal.Release();
            _pendingBroadcast?.TrySetResult();
        });

        _connection.On<object>("AnswerResult", _ => _answerOutcome?.TrySetResult(true));
        _connection.On<string>("Error", _ => _answerOutcome?.TrySetResult(false));
    }

    public async Task ConnectAndJoinAsync(
        string roomCode, Guid participantId, string participantToken, CancellationToken ct = default)
    {
        await _connection.StartAsync(ct);

        // participantToken - обов'язковий з 711c044 (підписаний токен для авторизації
        // на хабі); раніше третім параметром був опційний CancellationToken, тому старий
        // виклик із двома аргументами мовчки "працював" за рахунок дефолтного значення.
        // Зараз дефолту нема - без токена сервер відповість помилкою кількості аргументів.
        await _connection.InvokeAsync("RegisterParticipant", roomCode, participantId, participantToken, ct);
        await _connection.InvokeAsync("JoinRoomGroup", roomCode, ct);
    }

    // Викликається на клієнті, що ВІДПРАВЛЯЄ SubmitAnswer
    public async Task SubmitAnswerAsync(
        string roomCode, Guid participantId, Guid questionId, List<int> selectedOptionIndices,
        CancellationToken ct = default)
        => await _connection.InvokeAsync(
            "SubmitAnswer", roomCode, participantId, questionId, selectedOptionIndices, ct);

    public async Task<bool> SubmitAnswerAndGetOutcomeAsync(
        string roomCode, Guid participantId, Guid questionId, List<int> selectedOptionIndices,
        CancellationToken ct = default)
    {
        var outcome = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _answerOutcome = outcome;
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));

        try
        {
            await _connection.InvokeAsync(
                "SubmitAnswer", roomCode, participantId, questionId, selectedOptionIndices, timeoutCts.Token);
            return await outcome.Task.WaitAsync(timeoutCts.Token);
        }
        finally
        {
            _answerOutcome = null;
        }
    }

    public int LeaderboardUpdateCount => Volatile.Read(ref _leaderboardUpdateCount);

    public async Task<int> WaitForBroadcastCountAsync(int expectedCount, TimeSpan timeout, CancellationToken ct = default)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);

        while (LeaderboardUpdateCount < expectedCount)
        {
            try
            {
                await _broadcastSignal.WaitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                break;
            }
        }

        return Math.Min(LeaderboardUpdateCount, expectedCount);
    }

    // Викликається на клієнті, що СЛУХАЄ broadcast - повертає, скільки часу
    // пройшло від початку очікування до фактичного прилітання події
    public async Task<TimeSpan> AwaitBroadcastAsync(CancellationToken ct = default)
    {
        // Секундомір стартує ТУТ - у момент початку очікування, а не в обробнику On<object>.
        // Саме різниця "зараз" мінус "цей момент" і є latency доставки broadcast.
        var stopwatch = Stopwatch.StartNew();

        _pendingBroadcast = new TaskCompletionSource();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));

        await using var registration = timeoutCts.Token.Register(() =>
            _pendingBroadcast.TrySetException(new TimeoutException("No broadcast received within 10s.")));

        // Чекаємо, поки обробник On<object> вище викличе TrySetResult()
        await _pendingBroadcast.Task;

        return stopwatch.Elapsed;
    }

    public async ValueTask DisposeAsync()
    {
        await _connection.DisposeAsync();
        _broadcastSignal.Dispose();
    }
}
