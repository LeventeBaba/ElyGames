namespace ElyGames.Backend.Models;

public sealed class LogRetentionSettings
{
    public required bool AutomaticDeletionEnabled { get; init; }
    public required long RetentionSeconds { get; init; }
}
