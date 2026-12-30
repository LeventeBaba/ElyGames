using ElyGames.Backend.Abstractions.Repositories;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.EmailDelivery;
using ElyGames.Backend.Models;

namespace ElyGames.Backend.Tests.Fakes;

internal sealed class RecordingUserRepository : IUserRepository
{
    public User? InsertedUser { get; private set; }

    public string? LookedUpEmail { get; private set; }


    public Task<bool> TryInsertAsync(User user, CancellationToken cancellationToken)
    {
        InsertedUser = user;
        return Task.FromResult(true);
    }


    public Task<User?> FindByEmailAsync(string normalizedEmail, CancellationToken cancellationToken)
    {
        LookedUpEmail = normalizedEmail;
        return Task.FromResult<User?>(null);
    }


    public Task<UserRole?> TryUpdateLastSuccessfulLoginAsync(
        Guid userId, int credentialVersion, DateTimeOffset loggedInAt, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }


    public Task<EmailRecipient?> TryLockUnverifiedUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }


    public Task<bool> TryMarkEmailVerifiedAsync(
        Guid userId, DateTimeOffset verifiedAt, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }


    public Task<EmailRecipient?> TryLockPasswordResetUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }


    public Task<DateTimeOffset?> UpdatePasswordAsync(Guid userId, byte[] passwordHash, byte[] passwordSalt,
        CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }


    public Task<int> DeleteExpiredUnverifiedUsersAsync(CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }
}
