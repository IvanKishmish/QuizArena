using System.Globalization;

namespace QuizArena.ConsistencyTest;

// Той самий формат, що й CsvResultWriter з H2 (research/loadtest) - дописуємо
// в кінець, заголовок пишемо лише один раз, InvariantCulture, щоб десяткова
// крапка не перетворилась на кому.
public static class CsvResultWriter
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
                "RunAtUtc,RunLabel,Strategy,ConcurrentAttempts,AvailableSlots," +
                "SuccessCount,OverbookedBy,AvgLatencyMs,P95LatencyMs,P99LatencyMs");
        }

        var line = string.Join(',',
            runAtUtc.ToString("O"),
            runLabel,
            strategy,
            result.ConcurrentAttempts,
            result.AvailableSlots,
            result.SuccessCount,
            result.OverbookedBy,
            result.AvgLatencyMs.ToString("F3", CultureInfo.InvariantCulture),
            result.P95LatencyMs.ToString("F3", CultureInfo.InvariantCulture),
            result.P99LatencyMs.ToString("F3", CultureInfo.InvariantCulture));

        writer.WriteLine(line);
    }
}
