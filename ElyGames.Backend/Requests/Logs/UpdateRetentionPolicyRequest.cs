namespace ElyGames.Backend.Requests.Logs;

public sealed class UpdateRetentionPolicyRequest
{
    public required bool AutomaticDeletionEnabled { get; init; }
    public required TimeSpan RetentionPeriod { get; init; }
}
