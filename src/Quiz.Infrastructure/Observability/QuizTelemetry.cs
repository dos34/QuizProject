namespace Quiz.Infrastructure.Observability;

/// <summary>
/// Имена источников телеметрии. Договорённость между сервисами:
/// каждый сервис создаёт свой Meter с именем из этого класса, и он подхватывается автоматически
/// (обвязка подписана на шаблон <see cref="QuizMeters"/>).
///
/// Имена инструментов — snake_case без суффиксов: Prometheus-экспортер сам добавит
/// _total для счётчиков и единицу измерения (unit: "s" → _seconds).
/// Пример: CreateHistogram&lt;double&gt;("question_close_lag", unit: "s") → question_close_lag_seconds.
/// </summary>
public static class QuizTelemetry
{
    public const string ApiMeter = "Quiz.Api";
    public const string WorkerMeter = "Quiz.Worker";
    public const string RealtimeMeter = "Quiz.Realtime";

    /// <summary>Шаблон для подписки на все Meter'ы проекта.</summary>
    public const string QuizMeters = "Quiz.*";

    /// <summary>ActivitySource и Meter MassTransit (DiagnosticHeaders.DefaultListenerName).</summary>
    public const string MassTransitSource = "MassTransit";

    /// <summary>ActivitySource пакета MongoDB.Driver.Core.Extensions.DiagnosticSources.</summary>
    public static readonly string MongoSource =
        MongoDB.Driver.Core.Extensions.DiagnosticSources.DiagnosticsActivityEventSubscriber.ActivitySourceName;
}
