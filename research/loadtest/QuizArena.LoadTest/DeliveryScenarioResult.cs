namespace QuizArena.LoadTest;

public sealed record DeliveryScenarioResult(
    DateTimeOffset RunAtUtc,
    string ScenarioName,
    int InstanceCount,
    bool BackplaneEnabled,
    int ConnectionCount,
    int AcceptedSubmissions,
    int RejectedOrErroredSubmissions,
    int InfrastructureErrors,
    long ExpectedDeliveries,
    long ReceivedDeliveries,
    long MissingDeliveries,
    int ClientsMeetingExpected,
    int ClientsMeasured);
