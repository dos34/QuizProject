namespace Quiz.Infrastructure.Observability;

public static class QuizTelemetry
{
    public const string ApiMeter = "Quiz.Api";
    public const string WorkerMeter = "Quiz.Worker";
    public const string RealtimeMeter = "Quiz.Realtime";

    public const string QuizMeters = "Quiz.*";

    public const string MassTransitSource = "MassTransit";

    public static readonly string MongoSource =
        MongoDB.Driver.Core.Extensions.DiagnosticSources.DiagnosticsActivityEventSubscriber.ActivitySourceName;
}
