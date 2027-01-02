using ElyGames.Backend.Abstractions.Repositories;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Models;

namespace ElyGames.Backend.Services.Core;

public sealed class UserSecurityActionService : IUserSecurityActionService
{
    private readonly IUserSecurityActionRepository _repository;
    private readonly TimeProvider _clock;


    public UserSecurityActionService(IUserSecurityActionRepository repository, TimeProvider clock)
    {
        _repository = repository;
        _clock = clock;
    }




    public Task RecordAsync(Guid userId, SecurityActionType type, CancellationToken cancellationToken,
        Guid? deviceId = null, DateTimeOffset? occurredAtUtc = null, string? description = null)
    {
        if (!Enum.IsDefined(type))
        {
            throw new ArgumentOutOfRangeException(nameof(type));
        }

        if (description is { Length: > UserSecurityActionConstants.DescriptionMaxLength })
        {
            throw new ArgumentOutOfRangeException(nameof(description));
        }

        return _repository.InsertAsync(new UserSecurityAction
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Type = type,
            OccurredAtUtc = occurredAtUtc?.ToUniversalTime() ?? _clock.GetUtcNow(),
            Description = description,
            DeviceId = deviceId
        }, cancellationToken);
    }


    public async Task<int> CleanUpAsync(CancellationToken cancellationToken)
    {
        var deletedCount = 0;
        Guid? afterUserId = null;
        Guid[] userIds;
        do
        {
            userIds = await _repository.FindOversizedUserIdsAsync(afterUserId, cancellationToken);
            foreach (var userId in userIds)
            {
                int deleted;
                do
                {
                    deleted = await _repository.TrimOldestAsync(userId, cancellationToken);
                    deletedCount += deleted;
                }
                while (deleted == UserSecurityActionConstants.CleanupDeleteBatchSize);

                afterUserId = userId;
            }
        }
        while (userIds.Length == UserSecurityActionConstants.CleanupUserBatchSize);

        return deletedCount;
    }
}
