namespace ElyGames.Backend.Abstractions.Services.Core;

public interface IPasswordHasherService
{
    (byte[] Hash, byte[] Salt) HashPassword(ReadOnlySpan<byte> passwordSha512, CancellationToken cancellationToken);

    bool VerifyPassword(ReadOnlySpan<byte> passwordSha512, byte[]? storedHash, byte[]? storedSalt,
        CancellationToken cancellationToken);
}
