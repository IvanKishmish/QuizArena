namespace QuizArena.LoadTest;

public sealed record ScenarioResult(
    string ScenarioName,
    int InstanceCount,
    bool BackplaneEnabled,
    int ConnectionCount,
    double P50Ms,
    double P95Ms,
    double P99Ms,
    double MeanMs,
    int SuccessCount,
    int DroppedCount,
    DateTimeOffset RunAtUtc);