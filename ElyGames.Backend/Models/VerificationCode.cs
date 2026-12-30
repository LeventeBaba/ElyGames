using ElyGames.Backend.Internals.VerificationCodes;

namespace ElyGames.Backend.Models;

public sealed class VerificationCode
{
    public required Guid Id { get; init; }
    // Stores the format prefix followed by the hexadecimal digest of the random payload.
    public required string Code { get; init; }
    public required DateTimeOffset ExpiresAt { get; init; }
    public required VerificationCodeType Type { get; init; }
    public required Guid UserId { get; init; }
}