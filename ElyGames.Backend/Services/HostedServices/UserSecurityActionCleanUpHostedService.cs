using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using Microsoft.Data.SqlClient;

namespace ElyGames.Backend.Services.HostedServices;

public sealed class UserSecurityActionCleanUpHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _clock;
    private readonly ILogger<UserSecurityActionCleanUpHostedService> _logger;


    public UserSecurityActionCleanUpHostedService(IServiceScopeFactory scopeFactory, TimeProvider clock,
        ILogger<UserSecurityActionCleanUpHostedService> logger)
    {
        _scopeFactory = scopeFactory;
        _clock = clock;
        _logger = logger;
    }




    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(UserSecurityActionConstants.CleanupInterval, _clock);
        try
        {
            do
            {
                try
                {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    var actions = scope.ServiceProvider.GetRequiredService<IUserSecurityActionService>();
                    var deleted = await actions.CleanUpAsync(stoppingToken);
                    _logger.LogDebug("Pruned {DeletedCount} user security actions.", deleted);
                }
                catch (SqlException exception) when (!stoppingToken.IsCancellationRequested)
                {
                    _logger.LogWarning(exception, "User security action cleanup failed. It will retry on the next pass.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
