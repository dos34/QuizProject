using System.Diagnostics.Metrics;
using Quiz.Infrastructure.Observability;

namespace Quiz.Api.Services;

/// <summary>Свои метрики API. В Prometheus: answers_submitted_total{correct="true|false"}.</summary>
public sealed class ApiMetrics
{
    private readonly Counter<long> answersSubmitted;

    public ApiMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(QuizTelemetry.ApiMeter);
        answersSubmitted = meter.CreateCounter<long>(
            "answers_submitted",
            description: "Принятые ответы игроков, с разбивкой на правильные и неправильные");
    }

    public void AnswerSubmitted(bool correct) =>
        answersSubmitted.Add(1, new KeyValuePair<string, object?>("correct", correct ? "true" : "false"));
}
