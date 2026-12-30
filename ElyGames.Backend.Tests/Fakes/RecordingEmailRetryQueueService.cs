using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Internals.EmailDelivery;

namespace ElyGames.Backend.Tests.Fakes;

internal sealed class RecordingEmailRetryQueueService : IEmailRetryQueueService
{
    public List<(Email Email, Guid? UserId)> Pending { get; } = [];


    public Task<bool> TryEnqueueAsync(Email email, Guid? userId, CancellationToken cancellationToken)
    {
        Pending.Add((email, userId));
        return Task.FromResult(true);
    }


    public Task<(TimeSpan Delay, bool PauseForTransportFailure)> ProcessNextAsync(CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }
}
