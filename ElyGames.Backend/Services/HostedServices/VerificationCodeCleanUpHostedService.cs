using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using Microsoft.Data.SqlClient;

namespace ElyGames.Backend.Services.HostedServices;

public sealed class VerificationCodeCleanUpHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<VerificationCodeCleanUpHostedService> _logger;


    public VerificationCodeCleanUpHostedService(
        IServiceScopeFactory scopeFactory, ILogger<VerificationCodeCleanUpHostedService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }




    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(VerificationCodeConstants.CleanupInterval);

        try
        {
            do
            {
                try
                {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    var verificationCodeService = scope.ServiceProvider.GetRequiredService<IVerificationCodeService>();
                    var deletedCount = await verificationCodeService.DeleteExpiredAsync(stoppingToken);
                    _logger.LogDebug("Removed {DeletedCount} expired verification codes.", deletedCount);
                }
                catch (SqlException exception) when (!stoppingToken.IsCancellationRequested)
                {
                    _logger.LogWarning(exception, "Could not remove expired verification codes. Cleanup will retry on the next pass.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
