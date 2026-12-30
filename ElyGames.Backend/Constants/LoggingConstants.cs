namespace ElyGames.Backend.Constants;

public static class LoggingConstants
{
    public const string DirectorySetting = "Logging:File:Directory";
    public const string FilePrefix = "elygames-";
    public const string FileExtension = ".ndjson";
    public const string FileDateFormat = "yyyy-MM-dd";
    public const string FileContentType = "application/x-ndjson";
    public const string ErrorLevel = "Error";
    public const string CriticalLevel = "Critical";

    public const int EmailDeliveryFailureEventId = 1000;
    public const int EmailRetryFailureEventId = 1001;
    public const int EmailRetryDiscardedEventId = 1002;
    public const int EmailRetryQueuePrunedEventId = 1003;
    public const int EmailRetryWorkerFailureEventId = 1004;
    public const int PasswordResetWorkerFailureEventId = 1005;
    public const int PasswordResetQueueFullEventId = 1006;
    public const int DatabaseInitializationFailureEventId = 1007;
}
