using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Internals.VerificationCodes;
using ElyGames.Backend.Models;

namespace ElyGames.Backend.Tests.Fakes;

internal sealed class FakeVerificationCodeService : IVerificationCodeService
{
    public bool CanConsumeCode { get; init; }

    public List<Guid> IssuanceRequests { get; } = [];

    public List<Guid> ConsumptionRequests { get; } = [];


    public Task<IssuedVerificationCode?> IssueEmailConfirmationCodeIfMissingAsync(Guid userId, CancellationToken cancellationToken)
    {
        IssuanceRequests.Add(userId);
        return Task.FromResult<IssuedVerificationCode?>(null);
    }


    public Task<bool> TryConsumeEmailConfirmationCodeAsync(Guid userId, string code, CancellationToken cancellationToken)
    {
        ConsumptionRequests.Add(userId);
        return Task.FromResult(CanConsumeCode);
    }


    public Task<IssuedVerificationCode?> IssuePasswordResetCodeIfMissingAsync(Guid userId, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }


    public Task<VerificationCode?> FindActivePasswordResetCodeAsync(string code, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }


    public Task<bool> TryConsumePasswordResetCodeAsync(Guid codeId, Guid userId, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }


    public Task<int> DeleteExpiredAsync(CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }
}
