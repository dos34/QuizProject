using System.Diagnostics.Metrics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using Quiz.Domain.Entities;
using Quiz.Infrastructure.Messaging;
using Quiz.Infrastructure.Mongo;
using Quiz.Infrastructure.Observability;

namespace Quiz.Worker;

public sealed class WorkerMetrics : BackgroundService
{
    private static readonly string[] WorkerQueues =
    [
        "worker-game-started",
        "worker-close-question",
        "worker-advance-game",
        "worker-answer-submitted",
    ];

    private readonly Meter _meter = new(QuizTelemetry.WorkerMeter);
    private readonly Histogram<double> _questionCloseLag;
    private readonly MongoContext _db;
    private readonly RabbitMqOptions _rabbitMq;
    private readonly HttpClient _managementClient;
    private readonly ILogger<WorkerMetrics> _logger;
    private readonly Uri _queuesUri;
    private long _activeGamesValue;
    private long _tasksPendingValue;

    public WorkerMetrics(
        MongoContext db,
        IOptions<RabbitMqOptions> rabbitMq,
        IHttpClientFactory httpClientFactory,
        ILogger<WorkerMetrics> logger)
    {
        _db = db;
        _rabbitMq = rabbitMq.Value;
        _managementClient = httpClientFactory.CreateClient("rabbitmq-management");
        _logger = logger;
        _queuesUri = new Uri(
            $"http://{_rabbitMq.Host}:{_rabbitMq.ManagementPort}/api/queues/{Uri.EscapeDataString(_rabbitMq.VirtualHost)}");

        _questionCloseLag = _meter.CreateHistogram<double>(
            "question_close_lag",
            unit: "s",
            description: "Seconds between the question deadline and its successful close transition.");
        _meter.CreateObservableGauge(
            "active_games_total",
            () => Interlocked.Read(ref _activeGamesValue),
            description: "Number of active games in MongoDB.");
        _meter.CreateObservableGauge(
            "tasks_pending_total",
            () => Interlocked.Read(ref _tasksPendingValue),
            description: "Ready or unacknowledged messages in the worker RabbitMQ input queues.");
    }

    public override void Dispose()
    {
        _meter.Dispose();
        base.Dispose();
    }

    public void RecordQuestionClose(DateTime deadline, DateTime closedAt) =>
        _questionCloseLag.Record((closedAt - deadline).TotalSeconds);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));

        do
        {
            await RefreshActiveGamesAsync(stoppingToken);
            await RefreshPendingTasksAsync(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task RefreshActiveGamesAsync(CancellationToken cancellationToken)
    {
        try
        {
            var count = await _db.Games.CountDocumentsAsync(
                Builders<GameSession>.Filter.Eq(game => game.IsActive, true),
                cancellationToken: cancellationToken);
            Interlocked.Exchange(ref _activeGamesValue, count);
        }
        catch (MongoException ex)
        {
            _logger.LogError(ex, "Failed to refresh active game metric from MongoDB");
        }
    }

    private async Task RefreshPendingTasksAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, _queuesUri);
            var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_rabbitMq.Username}:{_rabbitMq.Password}"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);

            using var response = await _managementClient.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();

            var queues = await response.Content.ReadFromJsonAsync<RabbitQueue[]>(
                cancellationToken: cancellationToken);
            if (queues is null)
            {
                throw new JsonException("RabbitMQ returned an empty queue list.");
            }

            var pending = queues
                .Where(queue => queue.VirtualHost == _rabbitMq.VirtualHost
                    && WorkerQueues.Contains(queue.Name, StringComparer.Ordinal))
                .Sum(queue => queue.Messages);
            Interlocked.Exchange(ref _tasksPendingValue, pending);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Failed to refresh pending task metric from RabbitMQ Management API");
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Failed to parse RabbitMQ queue metrics response");
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Timed out refreshing RabbitMQ task metric");
        }
    }

    private sealed class RabbitQueue
    {
        [JsonPropertyName("name")]
        public required string Name { get; init; }

        [JsonPropertyName("vhost")]
        public required string VirtualHost { get; init; }

        [JsonPropertyName("messages")]
        public required long Messages { get; init; }
    }
}
