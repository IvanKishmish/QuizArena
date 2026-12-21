namespace QuizArena.ConsistencyTest;

public sealed record JoinResult(
    int ConcurrentAttempts,
    int AvailableSlots,
    int SuccessCount,
    int OverbookedBy,      // max(0, SuccessCount - AvailableSlots) — головна метрика коректності
    double AvgLatencyMs,
    double P95LatencyMs,
    double P99LatencyMs,
    int SuccessfulAttempts,
    int InfrastructureExceptionCount,
    double? SuccessfulAvgLatencyMs,
    double? SuccessfulP95LatencyMs,
    double? SuccessfulP99LatencyMs,
    int FailedAttempts,
    double? FailedAvgLatencyMs,
    double? FailedP95LatencyMs,
    double? FailedP99LatencyMs);
