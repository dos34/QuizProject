extern alias Worker;

using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Quiz.Api.Dtos;
using Quiz.Contracts;
using Quiz.Domain.Entities;
using Testcontainers.MongoDb;
using Testcontainers.RabbitMq;
using WorkerGameEngine = Worker::Quiz.Worker.Engine.GameEngine;

namespace Quiz.IntegrationTests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class IntegrationTestCollection : ICollectionFixture<IntegrationTestFixture>
{
    public const string Name = "integration";
}

[Collection(IntegrationTestCollection.Name)]
public sealed class GameFlowIntegrationTests(IntegrationTestFixture fixture)
{
    private static readonly string[] AnswerOptions = ["3", "4"];
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    [Fact]
    public async Task Invalid_quiz_request_returns_bad_request()
    {
        var host = await RegisterHostAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/quizzes")
        {
            Content = JsonContent.Create(new { title = "", questions = Array.Empty<object>() }, options: JsonOptions),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.Token);

        using var response = await fixture.ApiClient.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Api_messages_are_consumed_by_worker_and_persisted_in_mongodb()
    {
        var host = await RegisterHostAsync();
        var quiz = await PostAsync<QuizResponse>("/api/quizzes", new
        {
            title = "Integration quiz",
            questions = new[]
            {
                new
                {
                    text = "Сколько будет 2 + 2?",
                    options = AnswerOptions,
                    correctOptionIndex = 1,
                    timeLimitSeconds = 60,
                },
            },
        }, host.Token);
        var game = await PostAsync<CreateGameResponse>("/api/games", new CreateGameRequest(quiz.Id), host.Token);
        var player = await PostAsync<JoinGameResponse>("/api/games/join", new JoinGameRequest(game.Pin, "Player"));

        await PostAcceptedAsync($"/api/games/{game.GameId}/start", null, host.Token);

        var opened = await WaitForStateAsync(game.GameId, host.Token,
            state => state.CurrentQuestion is not null && state.Phase == QuestionPhase.Open);
        Assert.Null(opened.CurrentQuestion!.CorrectOptionIndex);

        await PostAcceptedAsync($"/api/games/{game.GameId}/answers",
            new SubmitAnswerRequest(0, 1), player.Token);

        var closed = await WaitForStateAsync(game.GameId, host.Token,
            state => state.Phase == QuestionPhase.Closed);
        Assert.Equal(1, closed.CurrentQuestion!.CorrectOptionIndex);

        await PostAcceptedAsync($"/api/games/{game.GameId}/next",
            new NextQuestionRequest(0, QuestionPhase.Closed), host.Token);

        var finished = await WaitForStateAsync(game.GameId, host.Token,
            state => state.Status == GameStatus.Finished);
        Assert.Equal(GameStatus.Finished, finished.Status);

        var leaderboard = await GetAsync<IReadOnlyList<LeaderboardEntry>>(
            $"/api/games/{game.GameId}/leaderboard", host.Token);
        var result = Assert.Single(leaderboard);
        Assert.Equal("Player", result.Nickname);
        Assert.True(result.Score > 0);
    }

    private async Task<TokenResponse> RegisterHostAsync() =>
        await PostAsync<TokenResponse>("/api/auth/register", new
        {
            login = $"host_{Guid.NewGuid():N}"[..20],
            password = "integration-password",
        });

    private async Task<TResponse> PostAsync<TResponse>(string path, object body, string? token = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(body, options: JsonOptions),
        };
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        using var response = await fixture.ApiClient.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<TResponse>(JsonOptions)
               ?? throw new InvalidOperationException($"The API returned an empty response for {path}.");
    }

    private async Task PostAcceptedAsync(string path, object? body, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: JsonOptions);
        }

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await fixture.ApiClient.SendAsync(request);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    private async Task<TResponse> GetAsync<TResponse>(string path, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await fixture.ApiClient.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<TResponse>(JsonOptions)
               ?? throw new InvalidOperationException($"The API returned an empty response for {path}.");
    }

    private async Task<GameStateResponse> WaitForStateAsync(
        Guid gameId,
        string token,
        Func<GameStateResponse, bool> predicate)
    {
        var timer = Stopwatch.StartNew();
        GameStateResponse? lastState = null;
        while (timer.Elapsed < TimeSpan.FromSeconds(20))
        {
            lastState = await GetAsync<GameStateResponse>($"/api/games/{gameId}", token);
            if (predicate(lastState))
            {
                return lastState;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100));
        }

        throw new TimeoutException($"Game did not reach the expected state. Last state: {lastState}.");
    }
}

public sealed class IntegrationTestFixture : IAsyncLifetime, IDisposable
{
    private readonly MongoDbContainer _mongo = new MongoDbBuilder("mongo:7").Build();
    private readonly RabbitMqContainer _rabbit = new RabbitMqBuilder("quiz/rabbitmq:integration")
        .WithUsername("integration")
        .WithPassword("integration-test-password")
        .WithPortBinding(5672, true)
        .WithPortBinding(15672, true)
        .Build();
    private ApiApplicationFactory? _apiFactory;
    private WorkerApplicationFactory? _workerFactory;
    private HttpClient? _apiClient;
    private HttpClient? _workerClient;
    private int _isDisposed;

    public HttpClient ApiClient =>
        _apiClient ?? throw new InvalidOperationException("The API test host has not started.");

    public async Task InitializeAsync()
    {
        await _mongo.StartAsync();
        await _rabbit.StartAsync();

        var settings = new Dictionary<string, string?>
        {
            ["Mongo:ConnectionString"] = _mongo.GetConnectionString(),
            ["Mongo:Database"] = $"quiz_integration_{Guid.NewGuid():N}",
            ["RabbitMq:Host"] = _rabbit.Hostname,
            ["RabbitMq:Port"] = _rabbit.GetMappedPublicPort(5672).ToString(),
            ["RabbitMq:ManagementPort"] = _rabbit.GetMappedPublicPort(15672).ToString(),
            ["RabbitMq:Username"] = "integration",
            ["RabbitMq:Password"] = "integration-test-password",
            ["Jwt:Key"] = "integration-test-signing-key-with-at-least-32-bytes",
        };

        _workerFactory = new WorkerApplicationFactory(settings);
        _workerClient = _workerFactory.CreateClient();
        _apiFactory = new ApiApplicationFactory(settings);
        _apiClient = _apiFactory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) != 0)
        {
            return;
        }

        _apiClient?.Dispose();
        _workerClient?.Dispose();
        _apiFactory?.Dispose();
        _workerFactory?.Dispose();
        await _rabbit.DisposeAsync();
        await _mongo.DisposeAsync();
    }

    public void Dispose() => DisposeAsync().GetAwaiter().GetResult();

    private abstract class ConfiguredApplicationFactory<TEntryPoint>(
        IReadOnlyDictionary<string, string?> settings) : WebApplicationFactory<TEntryPoint>
        where TEntryPoint : class
    {
        protected override IHost CreateHost(IHostBuilder builder)
        {
            // Pass settings to the entry point before it registers services.
            builder.UseEnvironment("Testing");
            builder.ConfigureHostConfiguration(configuration =>
                configuration.AddInMemoryCollection(settings));

            return base.CreateHost(builder);
        }
    }

    private sealed class ApiApplicationFactory(IReadOnlyDictionary<string, string?> settings)
        : ConfiguredApplicationFactory<Program>(settings);

    private sealed class WorkerApplicationFactory(IReadOnlyDictionary<string, string?> settings)
        : ConfiguredApplicationFactory<WorkerGameEngine>(settings);
}
