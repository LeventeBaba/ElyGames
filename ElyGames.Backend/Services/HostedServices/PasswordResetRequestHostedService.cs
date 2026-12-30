using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Internals.Auth;
using Microsoft.Data.SqlClient;

namespace ElyGames.Backend.Services.HostedServices;

public sealed class PasswordResetRequestHostedService : BackgroundService
{
    private readonly PasswordResetRequestQueue _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PasswordResetRequestHostedService> _logger;


    public PasswordResetRequestHostedService(PasswordResetRequestQueue queue, IServiceScopeFactory scopeFactory,
        ILogger<PasswordResetRequestHostedService> logger)
    {
        _queue = queue;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }




    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var email in _queue.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    var authService = scope.ServiceProvider.GetRequiredService<IAuthService>();
                    await authService.SendPasswordResetEmailAsync(email, stoppingToken);
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    var sqlError = exception as SqlException ?? exception.GetBaseException() as SqlException;
                    _logger.LogWarning(LoggingConstants.PasswordResetWorkerFailureEventId,
                        "Could not process a queued password-reset request. Error {ErrorType}, SQL error {SqlErrorNumber}.",
                        exception.GetType().Name, sqlError?.Number);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
