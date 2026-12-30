using System.Globalization;
using System.Text;
using ElyGames.Backend.Constants;
using Microsoft.Data.SqlClient;
using NLog;
using NLog.Config;
using NLog.Extensions.Logging;
using NLog.Layouts;
using NLog.Targets;

namespace ElyGames.Backend.Internals.Logging;

internal static class FileLoggingConfiguration
{
    public static void Register(ILoggingBuilder logging, FileLoggingOptions options)
    {
        logging.Services.AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider>(_ => CreateProvider(options));
    }


    private static NLogLoggerProvider CreateProvider(FileLoggingOptions options)
    {
        var target = new FileTarget("daily-file")
        {
            FileName = Layout.FromMethod(entry => options.GetFilePath(DateOnly.FromDateTime(entry.TimeStamp.ToUniversalTime()))),
            Layout = CreateLayout(),
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            CreateDirs = false,
            KeepFileOpen = false
        };
        var configuration = new LoggingConfiguration();
        configuration.AddRule(NLog.LogLevel.Trace, NLog.LogLevel.Fatal, target);
        var logFactory = new LogFactory { Configuration = configuration };

        return new NLogLoggerProvider(new NLogProviderOptions
        {
            IncludeScopes = true,
            CaptureMessageProperties = true,
            CaptureMessageTemplates = true,
            ShutdownOnDispose = true,
            AutoShutdown = false,
            RemoveLoggerFactoryFilter = false
        }, logFactory);
    }


    private static JsonLayout CreateLayout()
    {
        // Use message templates and selected fields. Exception messages and arbitrary scopes can contain secrets.
        return new JsonLayout
        {
            Attributes =
            {
                new JsonAttribute("timestamp", Layout.FromMethod(entry =>
                    entry.TimeStamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture))),
                new JsonAttribute("level", Layout.FromMethod(entry =>
                    entry.Level == NLog.LogLevel.Fatal ? LoggingConstants.CriticalLevel : entry.Level.Name)),
                new JsonAttribute("category", "${logger}"),
                new JsonAttribute("eventId", "${event-properties:item=EventId}"),
                new JsonAttribute("message", Layout.FromMethod(entry => entry.Message)),
                new JsonAttribute("traceId", "${scopeproperty:item=BeaverTraceId}"),
                new JsonAttribute("httpMethod", "${scopeproperty:item=BeaverHttpMethod}"),
                new JsonAttribute("statusCode", "${event-properties:item=StatusCode}"),
                new JsonAttribute("route", "${event-properties:item=BeaverRoute}"),
                new JsonAttribute("retryId", "${event-properties:item=RetryId}"),
                new JsonAttribute("attempt", "${event-properties:item=Attempt}"),
                new JsonAttribute("maximumAttempts", "${event-properties:item=MaximumAttempts}"),
                new JsonAttribute("outcome", "${event-properties:item=Outcome}"),
                new JsonAttribute("failureKind", "${event-properties:item=FailureKind}"),
                new JsonAttribute("failureReason", "${event-properties:item=FailureReason}"),
                new JsonAttribute("smtpStatusCode", "${event-properties:item=SmtpStatusCode}"),
                new JsonAttribute("nextAttemptAt", "${event-properties:item=NextAttemptAt:format=O}"),
                new JsonAttribute("expiredCount", "${event-properties:item=ExpiredCount}"),
                new JsonAttribute("exhaustedCount", "${event-properties:item=ExhaustedCount}"),
                new JsonAttribute("evictedCount", "${event-properties:item=EvictedCount}"),
                new JsonAttribute("errorType", "${event-properties:item=ErrorType}"),
                new JsonAttribute("startupStage", "${event-properties:item=StartupStage}"),
                new JsonAttribute("detectedSchemaVersion", "${event-properties:item=DetectedSchemaVersion}"),
                new JsonAttribute("minimumSchemaVersion", "${event-properties:item=MinimumSchemaVersion}"),
                new JsonAttribute("currentSchemaVersion", "${event-properties:item=CurrentSchemaVersion}"),
                new JsonAttribute("exceptionType", Layout.FromMethod(entry => entry.Exception?.GetType().FullName ?? string.Empty)),
                new JsonAttribute("stackTrace", Layout.FromMethod(entry => entry.Exception?.StackTrace ?? string.Empty)),
                new JsonAttribute("innerExceptionType", Layout.FromMethod(entry =>
                    entry.Exception?.InnerException?.GetBaseException().GetType().FullName ?? string.Empty)),
                new JsonAttribute("innerStackTrace", Layout.FromMethod(entry =>
                    entry.Exception?.InnerException?.GetBaseException().StackTrace ?? string.Empty)),
                new JsonAttribute("sqlErrorNumber", Layout.FromMethod(ReadSqlErrorNumber))
            }
        };
    }


    private static object ReadSqlErrorNumber(LogEventInfo entry)
    {
        if (entry.Exception?.GetBaseException() is SqlException exception)
        {
            return exception.Number;
        }

        return entry.Properties.TryGetValue("SqlErrorNumber", out var number) ? number ?? string.Empty : string.Empty;
    }
}
