namespace Quiz.Infrastructure.Auth;

public sealed class JwtOptions
{
    public const string Section = "Jwt";

    public string Key { get; set; } = "";
    public string Issuer { get; set; } = "quiz-api";
    public string Audience { get; set; } = "quiz";
    public TimeSpan HostTokenLifetime { get; set; } = TimeSpan.FromHours(12);
    public TimeSpan PlayerTokenLifetime { get; set; } = TimeSpan.FromHours(4);
}
