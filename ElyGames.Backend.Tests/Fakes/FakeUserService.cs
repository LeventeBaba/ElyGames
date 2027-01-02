using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.EmailDelivery;
using ElyGames.Backend.Models;
using ElyGames.Backend.Responses.Users;

namespace ElyGames.Backend.Tests.Fakes;

internal sealed class FakeUserService : IUserService
{
    public User? FoundUser { get; init; }

    public UserRole? ConfirmedRole { get; init; }

    public EmailRecipient? LockedRecipient { get; init; }

    public bool CanMarkEmailVerified { get; init; }

    public Guid? UpdatedUserId { get; private set; }


    public Task<User?> TryRegisterUnverifiedUserAsync(
        string emailAddress, string username, string? publicUsername, Language language, byte[] passwordHash,
        byte[] passwordSalt, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }


    public Task<User?> FindByEmailAsync(string emailAddress, CancellationToken cancellationToken)
    {
        return Task.FromResult(FoundUser);
    }


    public Task<UserPrivateInfoResponse?> GetPrivateUserInfoAsync(Guid userId, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }


    public Task<UserRole?> TryLockLoginEligibleUserAsync(Guid userId, int credentialVersion, CancellationToken cancellationToken)
    {
        UpdatedUserId = userId;
        return Task.FromResult(ConfirmedRole);
    }


    public Task<EmailRecipient?> TryLockUnverifiedUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        return Task.FromResult(LockedRecipient);
    }


    public Task<bool> TryMarkEmailVerifiedAsync(Guid userId, CancellationToken cancellationToken)
    {
        return Task.FromResult(CanMarkEmailVerified);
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
