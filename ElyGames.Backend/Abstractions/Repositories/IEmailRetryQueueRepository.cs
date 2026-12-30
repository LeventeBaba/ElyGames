using ElyGames.Backend.Models;

namespace ElyGames.Backend.Abstractions.Repositories;

public interface IEmailRetryQueueRepository
{
    Task<bool> TryEnqueueAsync(EmailRetryQueueItem item, CancellationToken cancellationToken);
    Task<EmailRetryQueueItem?> TryClaimNextAsync(DateTimeOffset now, CancellationToken cancellationToken);
    Task<DateTimeOffset?> GetNextWakeAtAsync(DateTimeOffset now, CancellationToken cancellationToken);
    Task<bool> DeleteClaimAsync(Guid id, Guid leaseId, CancellationToken cancellationToken);
    Task<bool> RescheduleClaimAsync(Guid id, Guid leaseId, DateTimeOffset nextAttemptAt, CancellationToken cancellationToken);
}
