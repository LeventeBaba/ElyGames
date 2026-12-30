using ElyGames.Backend.Internals.VerificationCodes;
using ElyGames.Backend.Models;

namespace ElyGames.Backend.Abstractions.Services.Core;

public interface IVerificationCodeService
{
    // The caller must hold the user's row lock in the shared transaction.
    Task<IssuedVerificationCode?> IssueEmailConfirmationCodeIfMissingAsync(Guid userId, CancellationToken cancellationToken);
    Task<bool> TryConsumeEmailConfirmationCodeAsync(Guid userId, string code, CancellationToken cancellationToken);
    Task<IssuedVerificationCode?> IssuePasswordResetCodeIfMissingAsync(Guid userId, CancellationToken cancellationToken);
    Task<VerificationCode?> FindActivePasswordResetCodeAsync(string code, CancellationToken cancellationToken);
    Task<bool> TryConsumePasswordResetCodeAsync(Guid codeId, Guid userId, CancellationToken cancellationToken);
    Task<int> DeleteExpiredAsync(CancellationToken cancellationToken);
}
