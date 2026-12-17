using System.ComponentModel.DataAnnotations;
using Quiz.Domain.Entities;

namespace Quiz.Api.Dtos;

public sealed record CreateGameRequest([Required(ErrorMessage = "Выберите викторину.")] Guid QuizId);

public sealed record CreateGameResponse(Guid GameId, string Pin);

public sealed record JoinGameRequest(
    [Required(ErrorMessage = "Введите PIN."),
     StringLength(6, MinimumLength = 6, ErrorMessage = "PIN должен состоять из 6 цифр.")]
    string Pin,
    [Required(ErrorMessage = "Введите никнейм."),
     StringLength(24, MinimumLength = 1, ErrorMessage = "Никнейм должен содержать от {2} до {1} символов.")]
    string Nickname);

public sealed record JoinGameResponse(Guid GameId, Guid PlayerId, string Nickname, string Token);

public sealed record SubmitAnswerRequest(int QuestionIndex, int OptionIndex);

public sealed record NextQuestionRequest(
    [Required(ErrorMessage = "Не указан номер вопроса.")] int? QuestionIndex,
    [Required(ErrorMessage = "Не указана фаза вопроса.")] QuestionPhase? Phase);

public sealed record SubmitAnswerResponse(bool Accepted, int ElapsedMs);

public sealed record GameSummary(
    Guid Id,
    string QuizTitle,
    string Pin,
    GameStatus Status,
    int TotalQuestions,
    DateTime CreatedAt,
    DateTime? FinishedAt);

public sealed record QuestionView(
    int Index,
    string Text,
    IReadOnlyList<string> Options,
    int TimeLimitSeconds,
    DateTime? StartedAt,
    DateTime? Deadline,
    int? CorrectOptionIndex,
    string? ImageUrl);

public sealed record GameStateResponse(
    Guid Id,
    string QuizTitle,
    string Pin,
    GameStatus Status,
    QuestionPhase Phase,
    int CurrentQuestionIndex,
    int TotalQuestions,
    QuestionView? CurrentQuestion,
    int PlayersCount,
    bool? HasAnsweredCurrent,
    DateTime ServerTime);

public sealed record PlayerView(Guid Id, string Nickname, int Score);

public sealed record GameStatsResponse(
    Guid GameId,
    string QuizTitle,
    GameStatus Status,
    int PlayersCount,
    int TotalQuestions,
    IReadOnlyList<Quiz.Domain.Rules.QuestionStat> Questions);
