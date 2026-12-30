namespace ElyGames.Backend.Constants;

public static class UserConstants
{
    public static readonly TimeSpan UnverifiedUserRetention = TimeSpan.FromDays(7);
    public static readonly TimeSpan UnverifiedUserCleanupInterval = TimeSpan.FromHours(12);
    public const int UnverifiedUserCleanupBatchSize = 128;
}
