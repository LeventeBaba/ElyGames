namespace ElyGames.Backend.Constants;

public static class UserSecurityActionConstants
{
    public const int SoftLimitPerUser = 1_000;
    public const int DescriptionMaxLength = 512;
    public const int CleanupUserBatchSize = 128;
    public const int CleanupDeleteBatchSize = 256;
    public static readonly TimeSpan CleanupInterval = TimeSpan.FromHours(6);
}
