using Quiz.Domain.Entities;
using Quiz.Domain.Rules;

namespace Quiz.UnitTests;

public class QuestionStatisticsTests
{
    private static GameSession Game(GameStatus status, int currentIndex, QuestionPhase phase) => new()
    {
        QuizTitle = "t",
        Pin = "123456",
        Status = status,
        CurrentQuestionIndex = currentIndex,
        Phase = phase,
        Questions =
        [
            new Question { Text = "q1", Options = ["a", "b", "c"], CorrectOptionIndex = 1 },
            new Question { Text = "q2", Options = ["a", "b"], CorrectOptionIndex = 0 },
            new Question { Text = "q3", Options = ["a", "b"], CorrectOptionIndex = 0 },
        ],
    };

    private static Answer A(int question, int option, int elapsedMs) =>
        new() { QuestionIndex = question, OptionIndex = option, ElapsedMs = elapsedMs, PlayerId = Guid.NewGuid() };

    [Fact]
    public void GameNotStarted_NoStats() =>
        Assert.Empty(QuestionStatistics.Build(Game(GameStatus.Lobby, -1, QuestionPhase.None), [], 3));

    [Fact]
    public void OnlyShownQuestions_AreIncluded()
    {
        var stats = QuestionStatistics.Build(Game(GameStatus.Running, 1, QuestionPhase.Open), [A(0, 1, 1000)], 2);

        Assert.Equal([0, 1], stats.Select(s => s.Index));
        Assert.False(stats[0].IsOpen);
        Assert.True(stats[1].IsOpen);
    }

    [Fact]
    public void CountsOptionsCorrectAndAverageTime()
    {
        var answers = new[] { A(0, 1, 1000), A(0, 1, 3000), A(0, 2, 2000) };

        var q = QuestionStatistics.Build(Game(GameStatus.Running, 0, QuestionPhase.Closed), answers, 4)[0];

        Assert.Equal([0, 2, 1], q.OptionCounts);
        Assert.Equal(3, q.AnsweredCount);
        Assert.Equal(2, q.CorrectCount);
        Assert.Equal(2000, q.AverageElapsedMs);
    }

    [Fact]
    public void CorrectRate_CountsNotAnsweredAsWrong()
    {
        // 1 правильный из 4 игроков, ответили только двое — доля 0.25, а не 0.5.
        var answers = new[] { A(0, 1, 1000), A(0, 0, 1000) };

        var q = QuestionStatistics.Build(Game(GameStatus.Running, 0, QuestionPhase.Closed), answers, 4)[0];

        Assert.Equal(0.25, q.CorrectRate);
    }

    [Fact]
    public void QuestionWithoutAnswers_HasNullAverageAndZeroRate()
    {
        var q = QuestionStatistics.Build(Game(GameStatus.Running, 0, QuestionPhase.Closed), [], 3)[0];

        Assert.Null(q.AverageElapsedMs);
        Assert.Equal(0, q.CorrectRate);
        Assert.Equal([0, 0, 0], q.OptionCounts);
    }

    [Fact]
    public void FinishedGame_IncludesAllQuestions_NoneOpen()
    {
        var stats = QuestionStatistics.Build(Game(GameStatus.Finished, 2, QuestionPhase.Closed), [], 1);

        Assert.Equal(3, stats.Count);
        Assert.All(stats, s => Assert.False(s.IsOpen));
    }

    [Fact]
    public void NoPlayers_RateIsZero()
    {
        var q = QuestionStatistics.Build(Game(GameStatus.Running, 0, QuestionPhase.Closed), [A(0, 1, 500)], 0)[0];

        Assert.Equal(0, q.CorrectRate);
    }
}
