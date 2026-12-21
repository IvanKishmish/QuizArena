using System.Globalization;

namespace QuizArena.LoadTest;

public static class CsvResultWriter
{
    public static void AppendResult(string filePath, ScenarioResult result)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var fileExists = File.Exists(filePath);

        using var writer = new StreamWriter(filePath, append: true);

        // Пишемо заголовок лише один раз - коли файл ще не існував
        if (!fileExists)
        {
            writer.WriteLine(
                "RunAtUtc,ScenarioName,InstanceCount,BackplaneEnabled,ConnectionCount," +
                "P50Ms,P95Ms,P99Ms,MeanMs,SuccessCount,DroppedCount");
        }

        // InvariantCulture - щоб десяткова крапка не перетворилась на кому
        var line = string.Join(',',
            result.RunAtUtc.ToString("O"),
            result.ScenarioName,
            result.InstanceCount,
            result.BackplaneEnabled,
            result.ConnectionCount,
            result.P50Ms.ToString("F1", CultureInfo.InvariantCulture),
            result.P95Ms.ToString("F1", CultureInfo.InvariantCulture),
            result.P99Ms.ToString("F1", CultureInfo.InvariantCulture),
            result.MeanMs.ToString("F1", CultureInfo.InvariantCulture),
            result.SuccessCount,
            result.DroppedCount);

        writer.WriteLine(line);
    }
}