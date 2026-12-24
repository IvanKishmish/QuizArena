using System.Globalization;

namespace QuizArena.ConsistencyTest;

// Separate outcome-conditioned latency data. The legacy h3_results.csv remains unchanged.
public static class LatencyDetailCsvWriter
{
    public static void AppendResult(
        string filePath, JoinStrategyKind strategy, string runLabel, JoinResult result, DateTimeOffset runAtUtc)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var fileExists = File.Exists(filePath);
        using var writer = new StreamWriter(filePath, append: true);

        if (!fileExists)
        {
            writer.WriteLine(
                "RunAtUtc,RunLabel,Strategy,ConcurrentAttempts,AvailableSlots,SuccessCount,FailedCount,InfrastructureExceptionCount," +
                "SuccessAvgLatencyMs,SuccessP95LatencyMs,SuccessP99LatencyMs," +
                "FailureAvgLatencyMs,FailureP95LatencyMs,FailureP99LatencyMs");
        }

        var line = string.Join(',',
            runAtUtc.ToString("O"),
            runLabel,
            strategy,
            result.ConcurrentAttempts,
            result.AvailableSlots,
            result.SuccessfulAttempts,
            result.FailedAttempts,
            result.InfrastructureExceptionCount,
            Format(result.SuccessfulAvgLatencyMs),
            Format(result.SuccessfulP95LatencyMs),
            Format(result.SuccessfulP99LatencyMs),
            Format(result.FailedAvgLatencyMs),
            Format(result.FailedP95LatencyMs),
            Format(result.FailedP99LatencyMs));

        writer.WriteLine(line);
    }

    private static string Format(double? value) =>
        value?.ToString("F3", CultureInfo.InvariantCulture) ?? string.Empty;
}
