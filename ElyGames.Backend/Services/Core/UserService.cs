using ElyGames.Backend.Abstractions.Repositories;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Exceptions;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.EmailDelivery;
using ElyGames.Backend.Models;
using ElyGames.Backend.Responses.Users;

namespace ElyGames.Backend.Services.Core;

public sealed class UserService : IUserService
{
    private readonly IUserRepository _userRepository;


    public UserService(IUserRepository userRepository)
    {
        _userRepository = userRepository;
    }




    public async Task<User?> TryRegisterUnverifiedUserAsync(string emailAddress, string username, string? publicUsername,
        Language language, byte[] passwordHash, byte[] passwordSalt, CancellationToken cancellationToken)
    {
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = NormalizeEmailAddress(emailAddress),
            Username = username,
            PublicUsername = publicUsername,
            PasswordHash = passwordHash,
            PasswordSalt = passwordSalt,
            Role = UserRole.UnverifiedUser,
            Language = language
        };

        var status = await _userRepository.TryInsertAsync(user, cancellationToken);
        return status switch
        {
            UserInsertStatus.Inserted => user,
            UserInsertStatus.DuplicateEmail => null,
            UserInsertStatus.DuplicateUsername => throw new UsernameAlreadyTakenException(),
            _ => throw new InvalidOperationException("Unexpected user insertion status.")
        };
    }


    public Task<User?> FindByEmailAsync(string emailAddress, CancellationToken cancellationToken)
    {
        return _userRepository.FindByEmailAsync(NormalizeEmailAddress(emailAddress), cancellationToken);
    }


    public async Task<UserPrivateInfoResponse?> GetPrivateUserInfoAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await _userRepository.FindPrivateInfoAsync(userId, cancellationToken);
        return user is null ? null : new UserPrivateInfoResponse(
            user.EmailAddress, user.Username, user.PublicUsername, user.Role.ToString(), user.Language.ToString());
    }


    public Task<UserRole?> TryLockLoginEligibleUserAsync(Guid userId, int credentialVersion, CancellationToken cancellationToken)
    {
        return _userRepository.TryLockLoginEligibleUserAsync(userId, credentialVersion, cancellationToken);
    }


    public Task<EmailRecipient?> TryLockUnverifiedUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        return _userRepository.TryLockUnverifiedUserAsync(userId, cancellationToken);
    }


    public Task<bool> TryMarkEmailVerifiedAsync(Guid userId, CancellationToken cancellationToken)
    {
        return _userRepository.TryMarkEmailVerifiedAsync(userId, cancellationToken);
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
