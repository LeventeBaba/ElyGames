using ElyGames.Backend.Models;

namespace ElyGames.Backend.Abstractions.Repositories;

public interface IUserSecurityActionRepository
{
    Task InsertAsync(UserSecurityAction action, CancellationToken cancellationToken);
    Task<Guid[]> FindOversizedUserIdsAsync(Guid? afterUserId, CancellationToken cancellationToken);
    Task<int> TrimOldestAsync(Guid userId, CancellationToken cancellationToken);
}
