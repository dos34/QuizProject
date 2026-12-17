using Quiz.Contracts.Events;

namespace Quiz.Realtime.Hubs;

public interface IGameClient
{
    Task PlayerJoined(PlayerJoined message);
    Task GameStarted(GameStarted message);
    Task QuestionStarted(QuestionStarted message);
    Task AnswerProgress(AnswerProgress message);
    Task QuestionClosed(QuestionClosed message);
    Task LeaderboardUpdated(LeaderboardUpdated message);
    Task GameFinished(GameFinished message);
}

public sealed record AnswerProgress(Guid GameId, int QuestionIndex, int AnsweredCount, int PlayersCount);
