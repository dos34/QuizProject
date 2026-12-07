using System.ComponentModel.DataAnnotations;
using Quiz.Domain.Entities;

namespace Quiz.Api.Dtos;

public sealed record QuestionDto(
    [Required(ErrorMessage = "Введите текст вопроса."),
     StringLength(500, ErrorMessage = "Текст вопроса не должен превышать {1} символов.")]
    string Text,
    [Required(ErrorMessage = "Добавьте варианты ответа.")] List<string> Options,
    int CorrectOptionIndex,
    int TimeLimitSeconds = 20,
    [StringLength(1000, ErrorMessage = "Ссылка на изображение не должна превышать {1} символов.")] string? ImageUrl = null)
{
    public Question ToEntity() => new()
    {
        Text = Text.Trim(),
        Options = Options.Select(o => o?.Trim() ?? "").ToList(),
        CorrectOptionIndex = CorrectOptionIndex,
        TimeLimitSeconds = TimeLimitSeconds,
        ImageUrl = ImageUrl,
    };

    public static QuestionDto From(Question q) =>
        new(q.Text, q.Options, q.CorrectOptionIndex, q.TimeLimitSeconds, q.ImageUrl);
}

public sealed record QuizRequest(
    [Required(ErrorMessage = "Введите название викторины."),
     StringLength(200, ErrorMessage = "Название викторины не должно превышать {1} символов.")]
    string Title,
    [StringLength(2000, ErrorMessage = "Описание не должно превышать {1} символов.")] string? Description,
    [Required(ErrorMessage = "Добавьте список вопросов.")] List<QuestionDto> Questions);

public sealed record QuizResponse(
    Guid Id,
    string Title,
    string? Description,
    IReadOnlyList<QuestionDto> Questions,
    DateTime CreatedAt,
    DateTime UpdatedAt)
{
    public static QuizResponse From(QuizEntity q) =>
        new(q.Id, q.Title, q.Description, q.Questions.Select(QuestionDto.From).ToList(), q.CreatedAt, q.UpdatedAt);
}

public sealed record QuizSummary(Guid Id, string Title, int QuestionsCount, DateTime UpdatedAt);
