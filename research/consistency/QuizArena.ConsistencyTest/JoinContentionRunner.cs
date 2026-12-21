using System.Diagnostics;
using QuizArena.ConsistencyTest.Strategies;

namespace QuizArena.ConsistencyTest;

public sealed class JoinContentionRunner
{
    public async Task<JoinResult> RunAsync(
        int concurrentAttempts,
        int availableSlots,
        IJoinStrategy strategy,
        CancellationToken ct = default)
    {
        await strategy.ResetAsync(availableSlots, ct);

        var latenciesMs = new double[concurrentAttempts];
        var successes = new bool[concurrentAttempts];
        var exceptionCount = 0;

        using var barrier = new Barrier(concurrentAttempts);
        var tasks = new Task[concurrentAttempts];

        for (var i = 0; i < concurrentAttempts; i++)
        {
            var index = i;

            tasks[index] = Task.Run(async () =>
            {
                barrier.SignalAndWait(ct);

                var stopwatch = Stopwatch.StartNew();

                try
                {
                    successes[index] = await strategy.TryJoinAsync(ct);
                }
                catch (Exception ex)
                {
                    Interlocked.Increment(ref exceptionCount);
                    successes[index] = false;

                    if (exceptionCount <= 3)
                        Console.WriteLine($"  [error] {strategy.Kind} attempt {index}: {ex.GetType().Name}: {ex.Message}");
                }

                stopwatch.Stop();
                latenciesMs[index] = stopwatch.Elapsed.TotalMilliseconds;
            }, ct);
        }

        await Task.WhenAll(tasks);

        if (exceptionCount > 0)
        {
            Console.WriteLine(
                $"  [{strategy.Kind}] {exceptionCount}/{concurrentAttempts} спроб впали з винятком - " +
                "перевір, чи це чесна відмова, чи межа тестового середовища (пул з'єднань тощо).");
        }

        var successCount = successes.Count(s => s);
        var overbookedBy = Math.Max(0, successCount - availableSlots);
        var successfulLatenciesMs = latenciesMs.Where((_, index) => successes[index]).ToArray();
        var failedLatenciesMs = latenciesMs.Where((_, index) => !successes[index]).ToArray();

        return new JoinResult(
            ConcurrentAttempts: concurrentAttempts,
            AvailableSlots: availableSlots,
            SuccessCount: successCount,
            OverbookedBy: overbookedBy,
            AvgLatencyMs: latenciesMs.Average(),
            P95LatencyMs: PercentileCalculator.Calculate(latenciesMs, 95),
            P99LatencyMs: PercentileCalculator.Calculate(latenciesMs, 99),
            SuccessfulAttempts: successfulLatenciesMs.Length,
            InfrastructureExceptionCount: exceptionCount,
            SuccessfulAvgLatencyMs: AverageOrNull(successfulLatenciesMs),
            SuccessfulP95LatencyMs: PercentileOrNull(successfulLatenciesMs, 95),
            SuccessfulP99LatencyMs: PercentileOrNull(successfulLatenciesMs, 99),
            FailedAttempts: failedLatenciesMs.Length,
            FailedAvgLatencyMs: AverageOrNull(failedLatenciesMs),
            FailedP95LatencyMs: PercentileOrNull(failedLatenciesMs, 95),
            FailedP99LatencyMs: PercentileOrNull(failedLatenciesMs, 99));
    }

    private static double? AverageOrNull(double[] values) =>
        values.Length == 0 ? null : values.Average();

    private static double? PercentileOrNull(double[] values, int percentile) =>
        values.Length == 0 ? null : PercentileCalculator.Calculate(values, percentile);
}
