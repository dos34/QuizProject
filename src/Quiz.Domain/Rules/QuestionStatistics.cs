using Quiz.Domain.Entities;

namespace Quiz.Domain.Rules;

/// <param name="Index">Номер вопроса (с нуля).</param>
/// <param name="IsOpen">Вопрос ещё принимает ответы — цифры могут измениться.</param>
/// <param name="OptionCounts">Сколько игроков выбрали каждый вариант.</param>
/// <param name="CorrectRate">Доля правильных от всех игроков игры: не ответивший считается ответившим неправильно.</param>
/// <param name="AverageElapsedMs">Среднее время ответа, null если ответов нет.</param>
public sealed record QuestionStat(
    int Index,
    string Text,
    int CorrectOptionIndex,
    bool IsOpen,
    IReadOnlyList<int> OptionCounts,
    int AnsweredCount,
    int CorrectCount,
    double CorrectRate,
    int? AverageElapsedMs);

public static class QuestionStatistics
{
    /// <summary>
    /// Статистика по каждому уже показанному вопросу игры. Не показанные вопросы не попадают в результат.
    /// Правильность считается по снимку вопроса в игре, а не по полю IsCorrect: так цифры есть и у открытого вопроса.
    /// </summary>
    public static IReadOnlyList<QuestionStat> Build(GameSession game, IEnumerable<Answer> answers, int playersCount)
    {
        var shown = game.Phase == QuestionPhase.None
            ? 0
            : Math.Min(game.CurrentQuestionIndex + 1, game.Questions.Count);

        var byQuestion = answers
            .Where(a => a.QuestionIndex >= 0 && a.QuestionIndex < shown)
            .ToLookup(a => a.QuestionIndex);

        var result = new List<QuestionStat>(shown);
        for (var i = 0; i < shown; i++)
        {
            var question = game.Questions[i];
            var list = byQuestion[i].ToList();

            var counts = new int[question.Options.Count];
            foreach (var a in list.Where(a => a.OptionIndex >= 0 && a.OptionIndex < counts.Length))
            {
                counts[a.OptionIndex]++;
            }

            var correct = list.Count(a => a.OptionIndex == question.CorrectOptionIndex);
            var isOpen = i == game.CurrentQuestionIndex
                         && game.Phase == QuestionPhase.Open
                         && game.Status == GameStatus.Running;

            result.Add(new QuestionStat(
                i,
                question.Text,
                question.CorrectOptionIndex,
                isOpen,
                counts,
                list.Count,
                correct,
                playersCount > 0 ? Math.Round((double)correct / playersCount, 3) : 0,
                list.Count > 0 ? (int)Math.Round(list.Average(a => a.ElapsedMs)) : null));
        }

        return result;
    }
}
