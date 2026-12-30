namespace ElyGames.Backend.Internals.VerificationCodes;

public sealed class IssuedVerificationCode
{
    public required string Code { get; init; }
    public required DateTimeOffset ExpiresAt { get; init; }
}
