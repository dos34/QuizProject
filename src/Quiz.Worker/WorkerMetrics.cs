using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using Prometheus;
using Quiz.Domain.Entities;
using Quiz.Infrastructure.Messaging;
using Quiz.Infrastructure.Mongo;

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

    private static readonly Histogram QuestionCloseLagSeconds = Metrics.CreateHistogram(
        "question_close_lag_seconds",
        "Seconds between the question deadline and its successful close transition; negative values mean early close.",
        new HistogramConfiguration
        {
            Buckets = [-30, -10, -5, -1, 0, 0.1, 0.5, 1, 2, 5, 10, 30, 60],
        });

    private static readonly Gauge ActiveGamesTotal = Metrics.CreateGauge(
        "active_games_total",
        "Number of active games in MongoDB.");

    private static readonly Gauge TasksPendingTotal = Metrics.CreateGauge(
        "tasks_pending_total",
        "Messages ready or unacknowledged in the worker's RabbitMQ input queues.");

    private readonly MongoContext _db;
    private readonly RabbitMqOptions _rabbitMq;
    private readonly HttpClient _managementClient;
    private readonly ILogger<WorkerMetrics> _logger;
    private readonly Uri _queuesUri;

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
            $"http://{_rabbitMq.Host}:15672/api/queues/{Uri.EscapeDataString(_rabbitMq.VirtualHost)}");
    }

    public void RecordQuestionClose(DateTime deadline, DateTime closedAt) =>
        QuestionCloseLagSeconds.Observe((closedAt - deadline).TotalSeconds);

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
            ActiveGamesTotal.Set(count);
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
            TasksPendingTotal.Set(pending);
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
            _logger.LogError(ex, "Timed out refreshing pending task metric from RabbitMQ Management API");
        }
    }

    private sealed class RabbitQueue
    {
        public RabbitQueue()
        {
        }

        [JsonPropertyName("name")]
        public required string Name { get; init; }

        [JsonPropertyName("vhost")]
        public required string VirtualHost { get; init; }

        [JsonPropertyName("messages")]
        public required long Messages { get; init; }
    }
}
