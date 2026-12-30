using ElyGames.Backend.Internals.VerificationCodes;

namespace ElyGames.Backend.Constants;

public static class VerificationCodeConstants
{
    public static readonly string CodePrefix = $"{(byte)VerificationCodeFormat.Base64Url32Bytes}-";
    public static readonly TimeSpan EmailConfirmationLifetime = TimeSpan.FromHours(24);
    public static readonly TimeSpan PasswordResetLifetime = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan CleanupInterval = TimeSpan.FromHours(6);
}
