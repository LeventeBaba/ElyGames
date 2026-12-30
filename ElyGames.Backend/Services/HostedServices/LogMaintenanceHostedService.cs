using ElyGames.Backend.Abstractions.Services.Core;
using Microsoft.Data.SqlClient;

namespace ElyGames.Backend.Services.HostedServices;

public sealed class LogMaintenanceHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _clock;
    private readonly ILogger<LogMaintenanceHostedService> _logger;


    public LogMaintenanceHostedService(IServiceScopeFactory scopeFactory, TimeProvider clock,
        ILogger<LogMaintenanceHostedService> logger)
    {
        _scopeFactory = scopeFactory;
        _clock = clock;
        _logger = logger;
    }




    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        DateOnly? lastAttempt = null;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var now = _clock.GetUtcNow();
                var today = DateOnly.FromDateTime(now.UtcDateTime);
                if (today != lastAttempt)
                {
                    lastAttempt = today;
                    await MaintainAsync(now, stoppingToken);
                }

                var nextMidnight = new DateTimeOffset(today.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
                var delay = nextMidnight - _clock.GetUtcNow();
                if (delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay, _clock, stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }


    private async Task MaintainAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var logging = scope.ServiceProvider.GetRequiredService<ILoggingService>();
            await logging.MaintainDailyFilesAsync(now, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or SqlException or InvalidOperationException)
        {
            _logger.LogWarning(exception, "Daily log maintenance could not finish. It will run again at the next UTC rollover.");
        }
    }
}
