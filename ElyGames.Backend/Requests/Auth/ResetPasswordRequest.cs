namespace ElyGames.Backend.Requests.Auth;

public sealed class ResetPasswordRequest
{
    public required string VerificationCode { get; init; }
    public required byte[] NewPasswordSHA512 { get; init; }
}