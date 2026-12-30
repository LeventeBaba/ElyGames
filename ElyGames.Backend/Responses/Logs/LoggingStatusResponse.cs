namespace ElyGames.Backend.Responses.Logs;

public sealed class LoggingStatusResponse
{
    public required bool AutomaticDeletionEnabled { get; init; }
    public required TimeSpan RetentionPeriod { get; init; }
    public required int LogFileCount { get; init; }
    public required IReadOnlyList<string> ServerErrorLogNames { get; init; }
}
