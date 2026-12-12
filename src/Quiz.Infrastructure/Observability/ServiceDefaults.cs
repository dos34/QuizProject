using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Elastic.Ingest.Elasticsearch;
using Elastic.Ingest.Elasticsearch.DataStreams;
using Elastic.Serilog.Sinks;
using Elastic.Transport;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace Quiz.Infrastructure.Observability;

public static class ServiceDefaults
{
    /// <summary>Общая обвязка для всех сервисов: Serilog (JSON в stdout) и health checks.</summary>
    public static WebApplicationBuilder AddQuizServiceDefaults(this WebApplicationBuilder builder, string serviceName)
    {
        var jsonLogs = builder.Configuration.GetValue("Logging:Json", !builder.Environment.IsDevelopment());

        builder.Services.AddSerilog((services, lc) =>
        {
            lc.MinimumLevel.Information()
                .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
                .MinimumLevel.Override("MassTransit", LogEventLevel.Information)
                .ReadFrom.Configuration(builder.Configuration)
                .ReadFrom.Services(services)
                .Enrich.FromLogContext()
                .Enrich.WithProperty("Service", serviceName);

            if (jsonLogs)
            {
                lc.WriteTo.Console(new RenderedCompactJsonFormatter());
            }
            else
            {
                lc.WriteTo.Console(outputTemplate:
                    "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj} {Properties:j}{NewLine}{Exception}");
            }

            var elasticUrl = builder.Configuration["Logging:Elastic:Url"];
            if (!string.IsNullOrWhiteSpace(elasticUrl))
            {
                var username = builder.Configuration["Logging:Elastic:Username"];
                var password = builder.Configuration["Logging:Elastic:Password"];
                if (string.IsNullOrWhiteSpace(username) != string.IsNullOrWhiteSpace(password))
                {
                    throw new InvalidOperationException(
                        "Logging:Elastic:Username and Logging:Elastic:Password must be configured together.");
                }

                lc.WriteTo.Elasticsearch(
                    [new Uri(elasticUrl, UriKind.Absolute)],
                    options =>
                    {
                        options.DataStream = new DataStreamName("logs", "quiz", serviceName);
                        options.BootstrapMethod = BootstrapMethod.Silent;
                    },
                    configureTransport: transport =>
                    {
                        if (!string.IsNullOrWhiteSpace(username) && password is not null)
                        {
                            transport.Authentication(new BasicAuthentication(username, password));
                        }
                    });
            }
        });

        builder.Services.AddHealthChecks();
        builder.AddQuizTelemetry(serviceName);
        return builder;
    }

    /// <summary>
    /// OpenTelemetry: трассировки (HTTP, MassTransit, Mongo) → OTLP (Jaeger) и метрики → Prometheus (/metrics).
    /// Экспорт трасс включается, только если задан OTEL_EXPORTER_OTLP_ENDPOINT. Без него трассы
    /// всё равно создаются, поэтому traceId есть в логах и передаётся через RabbitMQ между сервисами.
    /// </summary>
    private static void AddQuizTelemetry(this WebApplicationBuilder builder, string serviceName)
    {
        var otlpEndpoint = builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"];

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(r => r.AddService(serviceName))
            .WithTracing(t =>
            {
                t.AddAspNetCoreInstrumentation(o => o.Filter = ctx => !IsInfraPath(ctx.Request.Path))
                    .AddHttpClientInstrumentation()
                    .AddSource(QuizTelemetry.MassTransitSource)
                    .AddSource(QuizTelemetry.MongoSource);

                if (!string.IsNullOrWhiteSpace(otlpEndpoint))
                {
                    t.AddOtlpExporter(); // адрес берётся из OTEL_EXPORTER_OTLP_ENDPOINT
                }
            })
            .WithMetrics(m => m
                .AddAspNetCoreInstrumentation()   // http.server.request.duration: длительность и статус-коды
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation()      // GC, потоки, память
                .AddMeter(QuizTelemetry.MassTransitSource) // длительность обработки сообщений, ошибки consumer'ов
                .AddMeter(QuizTelemetry.QuizMeters)        // свои метрики сервисов: Quiz.Api, Quiz.Worker, Quiz.Realtime
                .AddPrometheusExporter());
    }

    private static bool IsInfraPath(PathString path) =>
        path.StartsWithSegments("/health") || path.StartsWithSegments("/metrics");

    public static WebApplication UseQuizServiceDefaults(this WebApplication app)
    {
        app.UseMiddleware<CorrelationIdMiddleware>();
        app.UseSerilogRequestLogging(o =>
        {
            // health-пробы Kubernetes не засоряют логи
            o.GetLevel = (ctx, _, ex) =>
                ex is not null || ctx.Response.StatusCode >= 500 ? LogEventLevel.Error
                : ctx.Request.Path.StartsWithSegments("/health") ? LogEventLevel.Verbose
                : LogEventLevel.Information;
        });
        return app;
    }

    /// <summary>
    /// /health/live — процесс жив; /health/ready — доступны зависимости (Mongo, RabbitMQ);
    /// /metrics — метрики для Prometheus. Через gateway наружу не публикуются.
    /// </summary>
    public static WebApplication MapQuizHealthChecks(this WebApplication app)
    {
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
        app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") });
        app.MapPrometheusScrapingEndpoint("/metrics");
        return app;
    }
}
