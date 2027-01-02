using ElyGames.Backend.Internals;

namespace ElyGames.Backend.Abstractions.Services.Core;

public interface IUserSecurityActionService
{
    Task RecordAsync(Guid userId, SecurityActionType type, CancellationToken cancellationToken,
        Guid? deviceId = null, DateTimeOffset? occurredAtUtc = null, string? description = null);

    Task<int> CleanUpAsync(CancellationToken cancellationToken);
}
