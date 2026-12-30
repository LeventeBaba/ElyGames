using ElyGames.Backend.Internals.EmailDelivery;

namespace ElyGames.Backend.Abstractions.Services.Core;

public interface IEmailRetryQueueService
{
    Task<bool> TryEnqueueAsync(Email email, Guid? userId, CancellationToken cancellationToken);
    Task<(TimeSpan Delay, bool PauseForTransportFailure)> ProcessNextAsync(CancellationToken cancellationToken);
}
