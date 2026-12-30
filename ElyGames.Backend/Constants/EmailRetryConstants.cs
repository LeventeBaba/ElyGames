namespace ElyGames.Backend.Constants;

public static class EmailRetryConstants
{
    public const int QueueCapacity = 100;
    public const int MaximumRetries = 5;
    public static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan IdleRecoveryInterval = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(15);
}
