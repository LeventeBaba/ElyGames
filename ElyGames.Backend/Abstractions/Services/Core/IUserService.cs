using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.EmailDelivery;
using ElyGames.Backend.Models;
using ElyGames.Backend.Responses.Users;

namespace ElyGames.Backend.Abstractions.Services.Core;

public interface IUserService
{
    Task<User?> TryRegisterUnverifiedUserAsync(string emailAddress, string username, string? publicUsername,
        Language language, byte[] passwordHash, byte[] passwordSalt, CancellationToken cancellationToken);

    Task<User?> FindByEmailAsync(string emailAddress, CancellationToken cancellationToken);

    Task<UserPrivateInfoResponse?> GetPrivateUserInfoAsync(Guid userId, CancellationToken cancellationToken);

    Task<UserRole?> TryLockLoginEligibleUserAsync(Guid userId, int credentialVersion, CancellationToken cancellationToken);

    Task<EmailRecipient?> TryLockUnverifiedUserAsync(Guid userId, CancellationToken cancellationToken);

    Task<bool> TryMarkEmailVerifiedAsync(Guid userId, CancellationToken cancellationToken);

    Task<EmailRecipient?> TryLockPasswordResetUserAsync(Guid userId, CancellationToken cancellationToken);

    Task<DateTimeOffset?> UpdatePasswordAsync(Guid userId, byte[] passwordHash, byte[] passwordSalt,
        CancellationToken cancellationToken);

    Task<int> DeleteExpiredUnverifiedUsersAsync(CancellationToken cancellationToken);
}
