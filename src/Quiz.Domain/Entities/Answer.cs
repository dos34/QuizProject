namespace Quiz.Domain.Entities;

public sealed class Answer
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GameId { get; set; }
    public int QuestionIndex { get; set; }
    public Guid PlayerId { get; set; }
    public int OptionIndex { get; set; }

    public DateTime SubmittedAt { get; set; }

    public int ElapsedMs { get; set; }

    public bool? IsCorrect { get; set; }
    public int Points { get; set; }
}
