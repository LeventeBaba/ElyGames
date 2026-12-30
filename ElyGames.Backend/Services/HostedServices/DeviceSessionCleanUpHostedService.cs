using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Exceptions;
using Microsoft.Data.SqlClient;

namespace ElyGames.Backend.Services.HostedServices;

public sealed class DeviceSessionCleanUpHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _clock;
    private readonly ILogger<DeviceSessionCleanUpHostedService> _logger;


    public DeviceSessionCleanUpHostedService(IServiceScopeFactory scopeFactory, TimeProvider clock,
        ILogger<DeviceSessionCleanUpHostedService> logger)
    {
        _scopeFactory = scopeFactory;
        _clock = clock;
        _logger = logger;
    }




    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(DeviceSessionConstants.CleanupInterval, _clock);
        try
        {
            do
            {
                try
                {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    var sessions = scope.ServiceProvider.GetRequiredService<IDeviceSessionService>();
                    await sessions.CleanUpAsync(stoppingToken);
                }
                catch (Exception exception) when ((exception is SqlException or SessionStoreUnavailableException)
                    && !stoppingToken.IsCancellationRequested)
                {
                    _logger.LogWarning(exception, "Device-session cleanup failed. It will retry on the next pass.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
