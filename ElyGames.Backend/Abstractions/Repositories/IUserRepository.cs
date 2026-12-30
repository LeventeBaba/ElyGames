using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.EmailDelivery;
using ElyGames.Backend.Models;

namespace ElyGames.Backend.Abstractions.Repositories;

public interface IUserRepository
{
    Task<bool> TryInsertAsync(User user, CancellationToken cancellationToken);

    Task<User?> FindByEmailAsync(string normalizedEmail, CancellationToken cancellationToken);

    Task<UserRole?> TryUpdateLastSuccessfulLoginAsync(Guid userId, int credentialVersion, DateTimeOffset loggedInAt,
        CancellationToken cancellationToken);

    Task<EmailRecipient?> TryLockUnverifiedUserAsync(Guid userId, CancellationToken cancellationToken);

    Task<bool> TryMarkEmailVerifiedAsync(Guid userId, DateTimeOffset verifiedAt, CancellationToken cancellationToken);

    Task<EmailRecipient?> TryLockPasswordResetUserAsync(Guid userId, CancellationToken cancellationToken);

    Task<DateTimeOffset?> UpdatePasswordAsync(Guid userId, byte[] passwordHash, byte[] passwordSalt,
        CancellationToken cancellationToken);

    Task<int> DeleteExpiredUnverifiedUsersAsync(CancellationToken cancellationToken);
}
