using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Driver;

namespace Quiz.Api.Errors;

/// <summary>Глобальная обработка исключений: единый формат ошибок (RFC 9457 ProblemDetails).</summary>
public sealed class GlobalExceptionHandler(
    IProblemDetailsService problemDetails,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var (status, title, detail) = exception switch
        {
            ValidationException e => (e.StatusCode, "Ошибка проверки данных", string.Join(" ", e.Errors)),
            AppException e => (e.StatusCode, TitleFor(e.StatusCode), e.Message),
            MongoWriteException { WriteError.Category: ServerErrorCategory.DuplicateKey } =>
                (StatusCodes.Status409Conflict, "Конфликт данных", "Такая запись уже существует."),
            UnauthorizedAccessException => (StatusCodes.Status401Unauthorized, "Ошибка авторизации", "Токен недействителен или срок его действия истёк."),
            BadHttpRequestException e => (e.StatusCode, "Некорректный запрос", "Не удалось обработать запрос. Проверьте формат данных."),
            _ => (StatusCodes.Status500InternalServerError, "Внутренняя ошибка сервера", "Что-то пошло не так. Попробуйте позже."),
        };

        if (status >= 500)
        {
            logger.LogError(exception, "Unhandled exception");
        }
        else
        {
            logger.LogInformation("Request failed with {StatusCode}: {Detail}", status, detail);
        }

        var problem = new ProblemDetails { Status = status, Title = title, Detail = detail };
        if (exception is ValidationException ve)
        {
            problem.Extensions["errors"] = ve.Errors;
        }

        httpContext.Response.StatusCode = status;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = exception,
        });
    }

    private static string TitleFor(int status) => status switch
    {
        StatusCodes.Status400BadRequest => "Некорректный запрос",
        StatusCodes.Status401Unauthorized => "Ошибка авторизации",
        StatusCodes.Status403Forbidden => "Доступ запрещён",
        StatusCodes.Status404NotFound => "Не найдено",
        StatusCodes.Status409Conflict => "Конфликт данных",
        _ => "Ошибка запроса",
    };
}
