using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Internals;

namespace ElyGames.Backend.Tests.Fakes;

internal sealed class FakeUserSecurityActionService : IUserSecurityActionService
{
    public Task RecordAsync(Guid userId, SecurityActionType type, CancellationToken cancellationToken,
        Guid? deviceId = null, DateTimeOffset? occurredAtUtc = null, string? description = null)
    {
        return Task.CompletedTask;
    }


    public Task<int> CleanUpAsync(CancellationToken cancellationToken)
    {
        return Task.FromResult(0);
    }
}
