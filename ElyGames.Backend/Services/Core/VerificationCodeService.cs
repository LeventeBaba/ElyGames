using System.Buffers;
using System.Buffers.Text;
using System.Security.Cryptography;
using ElyGames.Backend.Abstractions.Repositories;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Internals.VerificationCodes;
using ElyGames.Backend.Models;

namespace ElyGames.Backend.Services.Core;

public sealed class VerificationCodeService : IVerificationCodeService
{
    private readonly IVerificationCodeRepository _verificationCodeRepository;
    private readonly IDataValidationService _dataValidationService;


    public VerificationCodeService(
        IVerificationCodeRepository verificationCodeRepository, IDataValidationService dataValidationService)
    {
        _verificationCodeRepository = verificationCodeRepository;
        _dataValidationService = dataValidationService;
    }




    public Task<IssuedVerificationCode?> IssueEmailConfirmationCodeIfMissingAsync(
        Guid userId, CancellationToken cancellationToken)
    {
        return IssueCodeIfMissingAsync(userId, VerificationCodeType.EmailConfirmation,
            VerificationCodeConstants.EmailConfirmationLifetime, cancellationToken);
    }


    public Task<IssuedVerificationCode?> IssuePasswordResetCodeIfMissingAsync(
        Guid userId, CancellationToken cancellationToken)
    {
        return IssueCodeIfMissingAsync(userId, VerificationCodeType.PasswordReset,
            VerificationCodeConstants.PasswordResetLifetime, cancellationToken);
    }


    public async Task<VerificationCode?> FindActivePasswordResetCodeAsync(
        string code, CancellationToken cancellationToken)
    {
        Span<byte> payload = stackalloc byte[DataLengthConstants.VerificationCodeLengthBytes];
        if (!_dataValidationService.TryDecodeVerificationCode(code, payload))
        {
            return null;
        }

        var digest = VerificationCodeConstants.CodePrefix + Convert.ToHexStringLower(SHA256.HashData(payload));
        var stored = await _verificationCodeRepository.FindActiveByDigestAsync(VerificationCodeType.PasswordReset,
            digest, cancellationToken);
        return stored is not null && CodesMatch(stored.Code, code) ? stored : null;
    }


    public Task<bool> TryConsumePasswordResetCodeAsync(Guid codeId, Guid userId, CancellationToken cancellationToken)
    {
        return _verificationCodeRepository.TryConsumeAsync(codeId, userId, VerificationCodeType.PasswordReset, cancellationToken);
    }


    private async Task<IssuedVerificationCode?> IssueCodeIfMissingAsync(
        Guid userId, VerificationCodeType type, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        var activeCode = await _verificationCodeRepository.FindActiveAsync(userId, type, cancellationToken);
        if (activeCode is not null)
        {
            return null;
        }

        var randomBytes = RandomNumberGenerator.GetBytes(DataLengthConstants.VerificationCodeLengthBytes);
        var digest = SHA256.HashData(randomBytes);
        var prefix = VerificationCodeConstants.CodePrefix;
        var issuedCode = new IssuedVerificationCode
        {
            Code = prefix + Base64Url.EncodeToString(randomBytes),
            ExpiresAt = DateTimeOffset.UtcNow.Add(lifetime)
        };
        var code = new VerificationCode
        {
            Id = Guid.NewGuid(),
            Code = prefix + Convert.ToHexStringLower(digest),
            ExpiresAt = issuedCode.ExpiresAt,
            Type = type,
            UserId = userId
        };

        await _verificationCodeRepository.InsertAsync(code, cancellationToken);
        return issuedCode;
    }


    public async Task<bool> TryConsumeEmailConfirmationCodeAsync(Guid userId, string code, CancellationToken cancellationToken)
    {
        var activeCode = await _verificationCodeRepository.FindActiveAsync(
            userId, VerificationCodeType.EmailConfirmation, cancellationToken);
        return activeCode is not null && CodesMatch(activeCode.Code, code)
            && await _verificationCodeRepository.TryConsumeAsync(
                activeCode.Id, userId, VerificationCodeType.EmailConfirmation, cancellationToken);
    }


    public Task<int> DeleteExpiredAsync(CancellationToken cancellationToken)
    {
        return _verificationCodeRepository.DeleteExpiredAsync(cancellationToken);
    }


    private bool CodesMatch(string storedCode, string suppliedCode)
    {
        var prefix = VerificationCodeConstants.CodePrefix;
        Span<byte> payload = stackalloc byte[DataLengthConstants.VerificationCodeLengthBytes];
        Span<byte> storedDigest = stackalloc byte[SHA256.HashSizeInBytes];
        if (storedCode.Length != prefix.Length + storedDigest.Length * 2
            || !storedCode.StartsWith(prefix, StringComparison.Ordinal)
            || !_dataValidationService.TryDecodeVerificationCode(suppliedCode, payload)
            || Convert.FromHexString(storedCode.AsSpan(prefix.Length), storedDigest, out _, out _)
                != OperationStatus.Done)
        {
            return false;
        }

        Span<byte> suppliedDigest = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(payload, suppliedDigest);
        return CryptographicOperations.FixedTimeEquals(storedDigest, suppliedDigest);
    }
}
