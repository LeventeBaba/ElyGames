namespace ElyGames.Backend.Constants;

public static class DeviceSessionConstants
{
    public const string SectionName = "DeviceSessions";
    public const string ProofHeader = "DPoP";
    public const string NonceHeader = "DPoP-Nonce";
    public const string RateLimitPolicy = "AuthDeviceProof";
    public const int DefaultIdleDays = 7;
    public const int DefaultAbsoluteDays = 30;
    public const int DefaultInactiveDeviceDays = 90;
    public const int DefaultDeviceLimit = 10;
    public const int DefaultRefreshTokenLimit = 4096;
    public const int CleanupBatchSize = 100;
    public const int SecretSize = 32;
    public const int MaxProofLength = 4096;
    public const int MaxProofIdLength = 128;
    public static readonly TimeSpan ProofLifetime = TimeSpan.FromSeconds(90);
    public static readonly TimeSpan ProofClockTolerance = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan CleanupInterval = TimeSpan.FromMinutes(5);
}
