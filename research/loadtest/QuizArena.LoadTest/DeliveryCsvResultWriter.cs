using System.Globalization;

namespace QuizArena.LoadTest;

public static class DeliveryCsvResultWriter
{
    public static void AppendResult(string filePath, DeliveryScenarioResult result)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var exists = File.Exists(filePath);
        using var writer = new StreamWriter(filePath, append: true);
        if (!exists)
        {
            writer.WriteLine(
                "RunAtUtc,ScenarioName,InstanceCount,BackplaneEnabled,ConnectionCount," +
                "AcceptedSubmissions,RejectedOrErroredSubmissions,InfrastructureErrors," +
                "ExpectedDeliveries,ReceivedDeliveries,MissingDeliveries,ClientsMeetingExpected,ClientsMeasured");
        }

        writer.WriteLine(string.Join(',',
            result.RunAtUtc.ToString("O", CultureInfo.InvariantCulture),
            result.ScenarioName,
            result.InstanceCount,
            result.BackplaneEnabled,
            result.ConnectionCount,
            result.AcceptedSubmissions,
            result.RejectedOrErroredSubmissions,
            result.InfrastructureErrors,
            result.ExpectedDeliveries,
            result.ReceivedDeliveries,
            result.MissingDeliveries,
            result.ClientsMeetingExpected,
            result.ClientsMeasured));
    }
}
