using ElyGames.Backend.Requests.Logs;
using ElyGames.Backend.Responses.Logs;

namespace ElyGames.Backend.Abstractions.Services.Core;

public interface ILoggingService
{
    Task<LoggingStatusResponse> GetStatusAsync(CancellationToken cancellationToken);
    LogListResponse GetLogList(CancellationToken cancellationToken);
    (Stream Content, long Length)? OpenLog(DateOnly date, CancellationToken cancellationToken);
    Task UpdateRetentionPolicyAsync(UpdateRetentionPolicyRequest request, CancellationToken cancellationToken);
    Task MaintainDailyFilesAsync(DateTimeOffset utcNow, CancellationToken cancellationToken);
}
