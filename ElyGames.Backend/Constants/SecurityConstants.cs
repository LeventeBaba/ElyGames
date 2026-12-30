namespace ElyGames.Backend.Constants;

public static class SecurityConstants
{
    public const byte PasswordHashFormatVersion = 1;
    public const int PasswordHashIterations = 600_000;
    public const int PasswordSaltLengthBytes = 32;
    public const int PasswordHashLengthBytes = 32;

    public const int PasswordResetRequestQueueCapacity = 128;
    public const int PasswordResetRequestsPerClient = 10;
    public static readonly TimeSpan PasswordResetRequestWindow = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan PasswordResetQueueWarningInterval = TimeSpan.FromMinutes(5);
}
