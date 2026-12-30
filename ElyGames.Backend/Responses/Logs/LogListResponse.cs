namespace ElyGames.Backend.Responses.Logs;

public sealed class LogListResponse
{
    public required IReadOnlyList<string> LogNames { get; init; }
}
