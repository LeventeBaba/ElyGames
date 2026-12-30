using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using Microsoft.Data.SqlClient;

namespace ElyGames.Backend.Services.HostedServices;

public sealed class UnverifiedUserCleanUpHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<UnverifiedUserCleanUpHostedService> _logger;


    public UnverifiedUserCleanUpHostedService(
        IServiceScopeFactory scopeFactory, ILogger<UnverifiedUserCleanUpHostedService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }




    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(UserConstants.UnverifiedUserCleanupInterval);

        try
        {
            do
            {
                try
                {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    var users = scope.ServiceProvider.GetRequiredService<IUserService>();
                    var deleted = await users.DeleteExpiredUnverifiedUsersAsync(stoppingToken);
                    _logger.LogDebug("Removed {DeletedCount} expired unverified users.", deleted);
                }
                catch (SqlException exception) when (!stoppingToken.IsCancellationRequested)
                {
                    _logger.LogWarning(exception, "Unverified-user cleanup failed. It will run again on the next pass.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
