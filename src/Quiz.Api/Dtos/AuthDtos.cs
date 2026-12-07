using System.ComponentModel.DataAnnotations;

namespace Quiz.Api.Dtos;

public sealed record RegisterRequest(
    [Required(ErrorMessage = "Введите логин."),
     StringLength(32, MinimumLength = 3, ErrorMessage = "Логин должен содержать от {2} до {1} символов."),
     RegularExpression("^[a-zA-Z0-9_.-]+$", ErrorMessage = "Логин может содержать только латинские буквы, цифры и символы _.-")]
    string Login,
    [Required(ErrorMessage = "Введите пароль."),
     StringLength(100, MinimumLength = 6, ErrorMessage = "Пароль должен содержать не менее {2} символов.")]
    string Password);

public sealed record LoginRequest(
    [Required(ErrorMessage = "Введите логин.")] string Login,
    [Required(ErrorMessage = "Введите пароль.")] string Password);

public sealed record TokenResponse(string Token, DateTime ExpiresAt, Guid UserId, string Login);
