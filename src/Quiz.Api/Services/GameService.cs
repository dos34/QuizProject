using System.Security.Claims;
using MassTransit;
using MongoDB.Driver;
using Quiz.Api.Dtos;
using Quiz.Api.Errors;
using Quiz.Contracts;
using Quiz.Contracts.Commands;
using Quiz.Contracts.Events;
using Quiz.Domain.Entities;
using Quiz.Domain.Rules;
using Quiz.Infrastructure.Auth;
using Quiz.Infrastructure.Mongo;

namespace Quiz.Api.Services;

/// <summary>
/// Всё, что меняет состояние игры со стороны HTTP. API только переводит игру Lobby → Running
/// и принимает ответы; дальше игрой управляет Worker по событиям из RabbitMQ.
/// </summary>
public sealed class GameService(
    MongoContext db,
    QuizService quizzes,
    JwtTokenService tokens,
    IPublishEndpoint bus,
    GameEventLog journal,
    ApiMetrics metrics,
    TimeProvider time,
    ILogger<GameService> logger)
{
    private const int PinAttempts = 10;
    private const string Source = "api";

    public async Task<CreateGameResponse> CreateAsync(Guid hostId, Guid quizId, CancellationToken ct)
    {
        var quiz = await quizzes.LoadOwnedAsync(hostId, quizId, ct);
        if (quiz.Questions.Count == 0)
        {
            throw new ConflictException("В викторине нет вопросов.");
        }

        // PIN уникален среди активных игр (partial unique index). При коллизии просто пробуем другой.
        for (var attempt = 0; attempt < PinAttempts; attempt++)
        {
            var now = time.GetUtcNow().UtcDateTime;
            var game = new GameSession
            {
                QuizId = quiz.Id,
                HostId = hostId,
                QuizTitle = quiz.Title,
                Pin = PinGenerator.Generate(),
                Questions = quiz.Questions,
                CreatedAt = now,
                LastUpdated = now,
            };

            try
            {
                await db.Games.InsertOneAsync(game, cancellationToken: ct);
                logger.LogInformation("Game {GameId} created with PIN {Pin} for quiz {QuizId}", game.Id, game.Pin, quiz.Id);
                return new CreateGameResponse(game.Id, game.Pin);
            }
            catch (MongoWriteException e) when (e.WriteError.Category == ServerErrorCategory.DuplicateKey)
            {
                logger.LogDebug("PIN collision, retrying");
            }
        }

        throw new ConflictException("Не удалось создать PIN. Попробуйте ещё раз.");
    }

    public async Task<IReadOnlyList<GameSummary>> ListForHostAsync(Guid hostId, CancellationToken ct)
    {
        var games = await db.Games
            .Find(g => g.HostId == hostId)
            .SortByDescending(g => g.CreatedAt)
            .Limit(100)
            .ToListAsync(ct);

        return games
            .Select(g => new GameSummary(g.Id, g.QuizTitle, g.Pin, g.Status, g.Questions.Count, g.CreatedAt, g.FinishedAt))
            .ToList();
    }

    public async Task<GameStateResponse> GetStateAsync(Guid gameId, ClaimsPrincipal user, CancellationToken ct)
    {
        var game = await LoadVisibleAsync(gameId, user, ct);
        var playersCount = (int)await db.Players.CountDocumentsAsync(p => p.GameId == gameId, cancellationToken: ct);

        QuestionView? question = null;
        if (game.CurrentQuestion is { } q && game.Phase != QuestionPhase.None)
        {
            question = new QuestionView(
                game.CurrentQuestionIndex,
                q.Text,
                q.Options,
                q.TimeLimitSeconds,
                game.QuestionStartedAt,
                game.QuestionDeadline,
                game.Phase == QuestionPhase.Closed ? q.CorrectOptionIndex : null,
                q.ImageUrl);
        }

        bool? answered = null;
        if (user.IsPlayer() && game.Phase != QuestionPhase.None)
        {
            var playerId = user.GetSubjectId();
            var index = game.CurrentQuestionIndex;
            answered = await db.Answers
                .Find(a => a.GameId == gameId && a.QuestionIndex == index && a.PlayerId == playerId)
                .AnyAsync(ct);
        }

        return new GameStateResponse(
            game.Id,
            game.QuizTitle,
            game.Pin,
            game.Status,
            game.Phase,
            game.CurrentQuestionIndex,
            game.Questions.Count,
            question,
            playersCount,
            answered,
            time.GetUtcNow().UtcDateTime);
    }

    public async Task StartAsync(Guid hostId, Guid gameId, CancellationToken ct)
    {
        var game = await LoadOwnedAsync(hostId, gameId, ct);
        if (game.Status != GameStatus.Lobby)
        {
            throw new ConflictException("Игру нельзя запустить в текущем состоянии.");
        }

        if (!await db.Players.Find(p => p.GameId == gameId).AnyAsync(ct))
        {
            throw new ConflictException("Пока никто не присоединился к игре.");
        }

        var now = time.GetUtcNow().UtcDateTime;

        // Условный апдейт: при двойном клике «Старт» GameStarted опубликуется ровно один раз.
        var result = await db.Games.UpdateOneAsync(
            g => g.Id == gameId && g.Status == GameStatus.Lobby,
            Builders<GameSession>.Update
                .Set(g => g.Status, GameStatus.Running)
                .Set(g => g.StartedAt, now)
                .Set(g => g.LastUpdated, now),
            cancellationToken: ct);

        if (result.ModifiedCount == 0)
        {
            throw new ConflictException("Игра уже запущена.");
        }

        var message = new GameStarted(gameId, now);
        await bus.Publish(message, ct);
        await journal.WriteAsync(gameId, Source, message, ct);
        logger.LogInformation("Game {GameId} started", gameId);
    }

    /// <param name="seenQuestionIndex">Вопрос, который видел ведущий в момент клика.</param>
    /// <param name="seenPhase">Фаза этого вопроса на экране ведущего.</param>
    public async Task NextAsync(Guid hostId, Guid gameId, int seenQuestionIndex, QuestionPhase seenPhase, CancellationToken ct)
    {
        var game = await LoadOwnedAsync(hostId, gameId, ct);
        if (game.Status != GameStatus.Running)
        {
            throw new ConflictException("Нельзя перейти к следующему вопросу в текущем состоянии игры.");
        }

        if (game.Phase == QuestionPhase.None)
        {
            throw new ConflictException("Первый вопрос ещё не показан.");
        }

        // Команда относится к тому, что видел ведущий, а не к текущему состоянию игры.
        // Иначе второй клик «Далее», пришедший после открытия следующего вопроса, закрыл бы его сразу,
        // а второй клик «Закрыть», пришедший после закрытия, перескочил бы на следующий вопрос.
        if (game.CurrentQuestionIndex != seenQuestionIndex || game.Phase != seenPhase)
        {
            throw new ConflictException(
                "Состояние игры изменилось. Обновите страницу и попробуйте ещё раз.");
        }

        // Сами команды несут индекс вопроса, поэтому Worker отбросит их, если игра уйдёт дальше
        // между этой проверкой и обработкой сообщения.
        if (seenPhase == QuestionPhase.Closed)
        {
            await bus.Publish(new AdvanceGame(gameId, seenQuestionIndex), ct);
        }
        else
        {
            // «Далее» во время открытого вопроса = закрыть досрочно. Worker закроет идемпотентно.
            await bus.Publish(new CloseQuestion(gameId, seenQuestionIndex), ct);
        }
    }

    public async Task<JoinGameResponse> JoinAsync(JoinGameRequest request, CancellationToken ct)
    {
        var pin = request.Pin.Trim();
        var nickname = request.Nickname.Trim();
        if (!PinGenerator.IsValid(pin))
        {
            throw new ValidationException(["PIN должен состоять из 6 цифр."]);
        }

        if (nickname.Length == 0)
        {
            throw new ValidationException(["Введите никнейм."]);
        }

        var game = await db.Games.Find(g => g.Pin == pin && g.IsActive).FirstOrDefaultAsync(ct)
                   ?? throw new NotFoundException("Игра с таким PIN не найдена.");

        var player = new Player
        {
            GameId = game.Id,
            Nickname = nickname,
            NicknameKey = nickname.ToLowerInvariant(),
            JoinedAt = time.GetUtcNow().UtcDateTime,
        };

        try
        {
            await db.Players.InsertOneAsync(player, cancellationToken: ct);
        }
        catch (MongoWriteException e) when (e.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            throw new ConflictException("В этой игре уже есть игрок с таким никнеймом.");
        }

        var count = (int)await db.Players.CountDocumentsAsync(p => p.GameId == game.Id, cancellationToken: ct);
        var message = new PlayerJoined(game.Id, player.Id, player.Nickname, count);
        await bus.Publish(message, ct);
        await journal.WriteAsync(game.Id, Source, message, ct);

        var (token, _) = tokens.IssuePlayerToken(player.Id, game.Id, player.Nickname);
        return new JoinGameResponse(game.Id, player.Id, player.Nickname, token);
    }

    public async Task<SubmitAnswerResponse> SubmitAnswerAsync(
        Guid gameId, ClaimsPrincipal user, SubmitAnswerRequest request, CancellationToken ct)
    {
        // Время фиксируем сразу при входе в метод — до любых запросов в БД.
        var now = time.GetUtcNow().UtcDateTime;
        var playerId = user.GetSubjectId();
        if (user.GetGameId() != gameId)
        {
            throw new ForbiddenException("Токен игрока выдан для другой игры.");
        }

        var game = await db.Games.Find(g => g.Id == gameId).FirstOrDefaultAsync(ct)
                   ?? throw new NotFoundException("Игра не найдена.");

        var rejection = AnswerRules.Check(game, request.QuestionIndex, request.OptionIndex, now);
        if (rejection != AnswerRejection.None)
        {
            throw rejection == AnswerRejection.InvalidOption
                ? new ValidationException(["Выбранный вариант ответа не существует."])
                : new ConflictException("Ответ не принят: время вышло или вопрос уже закрыт.");
        }

        var elapsedMs = (int)Math.Max(0, (now - game.QuestionStartedAt!.Value).TotalMilliseconds);
        var answer = new Answer
        {
            GameId = gameId,
            QuestionIndex = request.QuestionIndex,
            PlayerId = playerId,
            OptionIndex = request.OptionIndex,
            SubmittedAt = now,
            ElapsedMs = elapsedMs,
        };

        try
        {
            await db.Answers.InsertOneAsync(answer, cancellationToken: ct);
        }
        catch (MongoWriteException e) when (e.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            throw new ConflictException("Вы уже ответили на этот вопрос.");
        }

        // Правильность считаем по снимку вопроса только для метрики. Очки начисляет Worker при закрытии.
        metrics.AnswerSubmitted(request.OptionIndex == game.Questions[request.QuestionIndex].CorrectOptionIndex);

        var questionIndex = request.QuestionIndex;
        var answered = (int)await db.Answers.CountDocumentsAsync(
            a => a.GameId == gameId && a.QuestionIndex == questionIndex, cancellationToken: ct);
        var players = (int)await db.Players.CountDocumentsAsync(p => p.GameId == gameId, cancellationToken: ct);

        await bus.Publish(new AnswerSubmitted(gameId, questionIndex, playerId, answered, players), ct);
        return new SubmitAnswerResponse(true, elapsedMs);
    }

    public async Task<IReadOnlyList<LeaderboardEntry>> GetLeaderboardAsync(Guid gameId, ClaimsPrincipal user, CancellationToken ct)
    {
        await LoadVisibleAsync(gameId, user, ct);
        var players = await db.Players.Find(p => p.GameId == gameId).ToListAsync(ct);
        return Leaderboard.Build(players);
    }

    public async Task<GameStatsResponse> GetStatsAsync(Guid hostId, Guid gameId, CancellationToken ct)
    {
        var game = await LoadOwnedAsync(hostId, gameId, ct);
        var players = (int)await db.Players.CountDocumentsAsync(p => p.GameId == gameId, cancellationToken: ct);

        // По индексу ux_game_question_player (префикс gameId). Ответов в игре не больше игроков × вопросов.
        var answers = await db.Answers.Find(a => a.GameId == gameId).ToListAsync(ct);

        return new GameStatsResponse(
            game.Id,
            game.QuizTitle,
            game.Status,
            players,
            game.Questions.Count,
            QuestionStatistics.Build(game, answers, players));
    }

    private async Task<GameSession> LoadOwnedAsync(Guid hostId, Guid gameId, CancellationToken ct)
    {
        var game = await db.Games.Find(g => g.Id == gameId && g.HostId == hostId).FirstOrDefaultAsync(ct);
        return game ?? throw new NotFoundException("Игра не найдена.");
    }

    /// <summary>Игру видят её ведущий и игроки этой игры.</summary>
    private async Task<GameSession> LoadVisibleAsync(Guid gameId, ClaimsPrincipal user, CancellationToken ct)
    {
        var game = await db.Games.Find(g => g.Id == gameId).FirstOrDefaultAsync(ct)
                   ?? throw new NotFoundException("Игра не найдена.");

        var allowed = (user.IsHost() && game.HostId == user.GetSubjectId())
                      || (user.IsPlayer() && user.GetGameId() == gameId);

        return allowed ? game : throw new NotFoundException("Игра не найдена.");
    }
}
