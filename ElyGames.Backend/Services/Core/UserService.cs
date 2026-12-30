using ElyGames.Backend.Abstractions.Repositories;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.EmailDelivery;
using ElyGames.Backend.Models;

namespace ElyGames.Backend.Services.Core;

public sealed class UserService : IUserService
{
    private readonly IUserRepository _userRepository;


    public UserService(IUserRepository userRepository)
    {
        _userRepository = userRepository;
    }




    public async Task<User?> TryRegisterUnverifiedUserAsync(string emailAddress, Language language, byte[] passwordHash,
        byte[] passwordSalt, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = NormalizeEmailAddress(emailAddress),
            PasswordHash = passwordHash,
            PasswordSalt = passwordSalt,
            Role = UserRole.UnverifiedUser,
            RegisteredAt = now,
            LastSuccessfulLoginAt = null,
            VerifiedAt = null,
            Language = language
        };

        return await _userRepository.TryInsertAsync(user, cancellationToken) ? user : null;
    }


    public Task<User?> FindByEmailAsync(string emailAddress, CancellationToken cancellationToken)
    {
        return _userRepository.FindByEmailAsync(NormalizeEmailAddress(emailAddress), cancellationToken);
    }


    public Task<UserRole?> TryRecordSuccessfulLoginAsync(Guid userId, int credentialVersion, CancellationToken cancellationToken)
    {
        return _userRepository.TryUpdateLastSuccessfulLoginAsync(userId, credentialVersion, DateTimeOffset.UtcNow, cancellationToken);
    }


    public Task<EmailRecipient?> TryLockUnverifiedUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        return _userRepository.TryLockUnverifiedUserAsync(userId, cancellationToken);
    }


    public Task<bool> TryMarkEmailVerifiedAsync(Guid userId, CancellationToken cancellationToken)
    {
        return _userRepository.TryMarkEmailVerifiedAsync(userId, DateTimeOffset.UtcNow, cancellationToken);
    }


    public Task<EmailRecipient?> TryLockPasswordResetUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        return _userRepository.TryLockPasswordResetUserAsync(userId, cancellationToken);
    }


    public Task<DateTimeOffset?> UpdatePasswordAsync(Guid userId, byte[] passwordHash, byte[] passwordSalt,
        CancellationToken cancellationToken)
    {
        return _userRepository.UpdatePasswordAsync(userId, passwordHash, passwordSalt, cancellationToken);
    }


    public Task<int> DeleteExpiredUnverifiedUsersAsync(CancellationToken cancellationToken)
    {
        return _userRepository.DeleteExpiredUnverifiedUsersAsync(cancellationToken);
    }


    private string NormalizeEmailAddress(string emailAddress)
    {
        return emailAddress.Trim().ToLowerInvariant();
    }
}
