using ElyGames.Backend.Abstractions.Services.Core;

namespace ElyGames.Backend.Tests.Fakes;

internal sealed class FakePasswordHasherService : IPasswordHasherService
{
    public bool PasswordMatches { get; init; }

    public List<(byte[]? Hash, byte[]? Salt)> VerificationCalls { get; } = [];


    public (byte[] Hash, byte[] Salt) HashPassword(
        ReadOnlySpan<byte> passwordSha512, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }


    public bool VerifyPassword(ReadOnlySpan<byte> passwordSha512, byte[]? storedHash, byte[]? storedSalt,
        CancellationToken cancellationToken)
    {
        VerificationCalls.Add((storedHash, storedSalt));
        return PasswordMatches;
    }
}
