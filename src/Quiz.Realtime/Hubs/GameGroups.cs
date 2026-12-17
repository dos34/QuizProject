namespace Quiz.Realtime.Hubs;

public static class GameGroups
{
    public static string All(Guid gameId) => $"game:{gameId}";

    public static string Host(Guid gameId) => $"game:{gameId}:host";
}
