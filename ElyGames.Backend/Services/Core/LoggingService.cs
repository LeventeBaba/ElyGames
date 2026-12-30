using System.Text.Json;
using ElyGames.Backend.Abstractions.Repositories;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Internals.Logging;
using ElyGames.Backend.Models;
using ElyGames.Backend.Requests.Logs;
using ElyGames.Backend.Responses.Logs;

namespace ElyGames.Backend.Services.Core;

public sealed class LoggingService : ILoggingService
{
    private readonly ILogRetentionSettingsRepository _settingsRepository;
    private readonly FileLoggingOptions _options;
    private readonly ILogger<LoggingService> _logger;


    public LoggingService(ILogRetentionSettingsRepository settingsRepository, FileLoggingOptions options,
        ILogger<LoggingService> logger)
    {
        _settingsRepository = settingsRepository;
        _options = options;
        _logger = logger;
    }




    public async Task<LoggingStatusResponse> GetStatusAsync(CancellationToken cancellationToken)
    {
        var settings = await GetSettingsAsync(cancellationToken);
        var errorNames = new List<string>();
        var fileCount = 0;
        foreach (var (path, _) in GetDailyFiles().OrderByDescending(file => file.Date))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (await ContainsServerErrorAsync(path, cancellationToken))
                {
                    errorNames.Add(Path.GetFileName(path));
                }

                fileCount++;
            }
            catch (FileNotFoundException)
            {
                // A daily cleanup may have removed the file since it was listed.
            }
            catch (DirectoryNotFoundException)
            {
                // The log directory may have been removed since it was listed.
            }
        }

        return new LoggingStatusResponse
        {
            AutomaticDeletionEnabled = settings.AutomaticDeletionEnabled,
            RetentionPeriod = TimeSpan.FromTicks(settings.RetentionSeconds * TimeSpan.TicksPerSecond),
            LogFileCount = fileCount,
            ServerErrorLogNames = errorNames
        };
    }


    public LogListResponse GetLogList(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var names = GetDailyFiles().OrderByDescending(file => file.Date)
            .Select(file => Path.GetFileName(file.Path)).ToArray();
        return new LogListResponse { LogNames = names };
    }


    public (Stream Content, long Length)? OpenLog(DateOnly date, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = _options.GetFilePath(date);
        try
        {
            if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            {
                return null;
            }

            var stream = OpenDailyFileForReading(path);
            try
            {
                return (stream, stream.Length);
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }


    public Task UpdateRetentionPolicyAsync(UpdateRetentionPolicyRequest request, CancellationToken cancellationToken)
    {
        var settings = new LogRetentionSettings
        {
            AutomaticDeletionEnabled = request.AutomaticDeletionEnabled,
            RetentionSeconds = request.RetentionPeriod.Ticks / TimeSpan.TicksPerSecond
        };
        return _settingsRepository.UpdateAsync(settings, cancellationToken);
    }


    public async Task MaintainDailyFilesAsync(DateTimeOffset utcNow, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _options.EnsureDirectory();
        var today = DateOnly.FromDateTime(utcNow.UtcDateTime);
        EnsureDailyFile(today);

        var settings = await GetSettingsAsync(cancellationToken);
        if (!settings.AutomaticDeletionEnabled)
        {
            return;
        }

        var retention = TimeSpan.FromTicks(settings.RetentionSeconds * TimeSpan.TicksPerSecond);
        foreach (var (path, date) in GetDailyFiles())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (date >= today || utcNow - date.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc) < retention)
            {
                continue;
            }

            try
            {
                File.Delete(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(exception, "Could not delete expired log file {LogFileName}.", Path.GetFileName(path));
            }
        }
    }


    private async Task<LogRetentionSettings> GetSettingsAsync(CancellationToken cancellationToken)
    {
        return await _settingsRepository.GetAsync(cancellationToken)
            ?? throw new InvalidOperationException("The log retention settings row is missing.");
    }


    private void EnsureDailyFile(DateOnly date)
    {
        var path = _options.GetFilePath(date);
        try
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        }
        catch (IOException) when (File.Exists(path))
        {
            // NLog or an earlier startup may already have opened today's file.
        }
    }


    private IEnumerable<(string Path, DateOnly Date)> GetDailyFiles()
    {
        string[] paths;
        try
        {
            paths = Directory.GetFiles(_options.DirectoryPath, $"{LoggingConstants.FilePrefix}*{LoggingConstants.FileExtension}",
                new EnumerationOptions
                {
                    IgnoreInaccessible = false,
                    AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Directory
                });
        }
        catch (DirectoryNotFoundException)
        {
            yield break;
        }

        foreach (var path in paths)
        {
            if (FileLoggingOptions.TryParseFileName(Path.GetFileName(path), out var date))
            {
                yield return (path, date);
            }
        }
    }


    private async Task<bool> ContainsServerErrorAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = OpenDailyFileForReading(path);
        using var reader = new StreamReader(stream);
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            try
            {
                using var document = JsonDocument.Parse(line);
                var entry = document.RootElement;
                if (entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("level", out var level)
                    && level.ValueKind == JsonValueKind.String
                    && level.GetString() is LoggingConstants.ErrorLevel or LoggingConstants.CriticalLevel)
                {
                    return true;
                }
            }
            catch (JsonException)
            {
                // The current file can end with an entry whose write is still in progress.
            }
        }

        return false;
    }


    private FileStream OpenDailyFileForReading(string path)
    {
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
    }
}
