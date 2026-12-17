using Quiz.Contracts;

namespace Quiz.Domain.Entities;

public sealed record PendingQuestionResult(
    Guid Id,
    int QuestionIndex,
    int CorrectOptionIndex,
    int[] OptionCounts,
    bool IsLastQuestion,
    LeaderboardEntry[] Leaderboard);

public enum GameStatus
{
    Lobby,
    Running,
    Finished,
    Abandoned,
}

public enum QuestionPhase
{
    None,
    Open,
    Closed,
}

public sealed class GameSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid QuizId { get; set; }
    public Guid HostId { get; set; }
    public required string QuizTitle { get; set; }
    public required string Pin { get; set; }

    public List<Question> Questions { get; set; } = [];

    public GameStatus Status { get; set; } = GameStatus.Lobby;

    public bool IsActive { get; set; } = true;

    public int CurrentQuestionIndex { get; set; } = -1;
    public QuestionPhase Phase { get; set; } = QuestionPhase.None;
    public DateTime? QuestionStartedAt { get; set; }
    public DateTime? QuestionDeadline { get; set; }
    public PendingQuestionResult? PendingQuestionResult { get; set; }

    public string? LeaseOwner { get; set; }
    public DateTime? LeaseUntil { get; set; }
    public int Attempts { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public DateTime LastUpdated { get; set; } = DateTime.UtcNow;

    public Question? CurrentQuestion =>
        CurrentQuestionIndex >= 0 && CurrentQuestionIndex < Questions.Count ? Questions[CurrentQuestionIndex] : null;

    public bool IsLastQuestion => CurrentQuestionIndex == Questions.Count - 1;
}
