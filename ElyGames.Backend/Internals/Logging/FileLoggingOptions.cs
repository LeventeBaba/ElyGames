using System.Globalization;
using ElyGames.Backend.Constants;

namespace ElyGames.Backend.Internals.Logging;

public sealed class FileLoggingOptions
{
    public required string DirectoryPath { get; init; }


    public static FileLoggingOptions Load(IConfiguration configuration)
    {
        var path = configuration[LoggingConstants.DirectorySetting];
        if (string.IsNullOrWhiteSpace(path))
        {
            var userDataPath = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolderOption.DoNotVerify);
            if (string.IsNullOrWhiteSpace(userDataPath))
            {
                throw new InvalidOperationException($"Set {LoggingConstants.DirectorySetting} when a local user data directory is unavailable.");
            }

            path = Path.Combine(userDataPath, "ElyGames", "Logs");
        }

        if (!Path.IsPathFullyQualified(path))
        {
            throw new InvalidOperationException($"{LoggingConstants.DirectorySetting} must be an absolute directory path.");
        }

        return new FileLoggingOptions { DirectoryPath = Path.GetFullPath(path) };
    }


    public string GetFilePath(DateOnly utcDate)
    {
        var date = utcDate.ToString(LoggingConstants.FileDateFormat, CultureInfo.InvariantCulture);
        return Path.Combine(DirectoryPath, LoggingConstants.FilePrefix + date + LoggingConstants.FileExtension);
    }


    public static bool TryParseFileName(string? name, out DateOnly date)
    {
        date = default;
        return name is not null
            && name.Length == LoggingConstants.FilePrefix.Length + LoggingConstants.FileDateFormat.Length + LoggingConstants.FileExtension.Length
            && name.StartsWith(LoggingConstants.FilePrefix, StringComparison.Ordinal)
            && name.EndsWith(LoggingConstants.FileExtension, StringComparison.Ordinal)
            && DateOnly.TryParseExact(name.AsSpan(LoggingConstants.FilePrefix.Length, LoggingConstants.FileDateFormat.Length),
                LoggingConstants.FileDateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }


    public void EnsureDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(DirectoryPath);
        }
        else
        {
            Directory.CreateDirectory(DirectoryPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }
}
