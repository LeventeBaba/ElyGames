namespace ElyGames.Backend.Models;

public sealed class EmailRetryQueueItem
{
    public required Guid Id { get; init; }
    public Guid? UserId { get; init; }
    public required byte[] ProtectedMessage { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public required DateTimeOffset LastTriedSendingAt { get; init; }
    public required DateTimeOffset NextAttemptAt { get; init; }
    public DateTimeOffset? ExpiresAt { get; init; }
    public int RetryCount { get; init; }
    public Guid? LeaseId { get; init; }
    public DateTimeOffset? LeaseExpiresAt { get; init; }
}
