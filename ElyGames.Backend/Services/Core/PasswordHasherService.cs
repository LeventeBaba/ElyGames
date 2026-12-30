using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using System.Security.Cryptography;

namespace ElyGames.Backend.Services.Core;

public sealed class PasswordHasherService : IPasswordHasherService
{
    private const int HashVersionLengthBytes = 1;
    private const int StoredHashLengthBytes = HashVersionLengthBytes + SecurityConstants.PasswordHashLengthBytes;

    private static readonly byte[] DummySalt = RandomNumberGenerator.GetBytes(SecurityConstants.PasswordSaltLengthBytes);
    private static readonly byte[] DummyHash = RandomNumberGenerator.GetBytes(SecurityConstants.PasswordHashLengthBytes);


    public (byte[] Hash, byte[] Salt) HashPassword(ReadOnlySpan<byte> passwordSha512, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(
            passwordSha512.Length, DataLengthConstants.PasswordSha512LengthBytes, nameof(passwordSha512));
        cancellationToken.ThrowIfCancellationRequested();

        var salt = RandomNumberGenerator.GetBytes(SecurityConstants.PasswordSaltLengthBytes);
        var storedHash = new byte[StoredHashLengthBytes];

        // Version 1 identifies PBKDF2-HMAC-SHA256 and the corresponding iteration count.
        storedHash[0] = SecurityConstants.PasswordHashFormatVersion;
        DeriveHash(passwordSha512, salt, storedHash.AsSpan(HashVersionLengthBytes));
        cancellationToken.ThrowIfCancellationRequested();

        return (storedHash, salt);
    }


    public bool VerifyPassword(ReadOnlySpan<byte> passwordSha512, byte[]? storedHash, byte[]? storedSalt,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(
            passwordSha512.Length, DataLengthConstants.PasswordSha512LengthBytes, nameof(passwordSha512));
        cancellationToken.ThrowIfCancellationRequested();

        var hasSupportedCredential = storedHash is { Length: StoredHashLengthBytes }
            && storedHash[0] == SecurityConstants.PasswordHashFormatVersion
            && storedSalt is { Length: SecurityConstants.PasswordSaltLengthBytes };

        // Missing or malformed credentials still incur the same derivation and comparison.
        ReadOnlySpan<byte> salt = hasSupportedCredential ? storedSalt.AsSpan() : DummySalt;
        ReadOnlySpan<byte> expectedHash = hasSupportedCredential ? storedHash.AsSpan(HashVersionLengthBytes) : DummyHash;
        Span<byte> actualHash = stackalloc byte[SecurityConstants.PasswordHashLengthBytes];

        try
        {
            DeriveHash(passwordSha512, salt, actualHash);
            cancellationToken.ThrowIfCancellationRequested();

            var hashMatches = CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
            return hasSupportedCredential && hashMatches;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(actualHash);
        }
    }


    private void DeriveHash(ReadOnlySpan<byte> passwordSha512, ReadOnlySpan<byte> salt, Span<byte> destination)
    {
        Rfc2898DeriveBytes.Pbkdf2(passwordSha512, salt, destination, SecurityConstants.PasswordHashIterations,
            HashAlgorithmName.SHA256);
    }
}
