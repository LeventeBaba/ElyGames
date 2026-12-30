using ElyGames.Backend.Internals.VerificationCodes;
using ElyGames.Backend.Models;

namespace ElyGames.Backend.Abstractions.Repositories;

public interface IVerificationCodeRepository
{
    Task<VerificationCode?> FindActiveAsync(Guid userId, VerificationCodeType type, CancellationToken cancellationToken);

    Task<VerificationCode?> FindActiveByDigestAsync(VerificationCodeType type, string digest, CancellationToken cancellationToken);

    Task InsertAsync(VerificationCode verificationCode, CancellationToken cancellationToken);

    Task<bool> TryConsumeAsync(Guid codeId, Guid userId, VerificationCodeType type, CancellationToken cancellationToken);

    Task<int> DeleteExpiredAsync(CancellationToken cancellationToken);
}
