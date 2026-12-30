using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Internals.EmailDelivery;
using Microsoft.Data.SqlClient;

namespace ElyGames.Backend.Services.HostedServices;

public sealed class EmailRetryHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly EmailRetrySignal _signal;
    private readonly TimeProvider _clock;
    private readonly ILogger<EmailRetryHostedService> _logger;


    public EmailRetryHostedService(IServiceScopeFactory scopeFactory, EmailRetrySignal signal, TimeProvider clock,
        ILogger<EmailRetryHostedService> logger)
    {
        _scopeFactory = scopeFactory;
        _signal = signal;
        _clock = clock;
        _logger = logger;
    }




    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                TimeSpan delay;
                bool pause;
                try
                {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    var queue = scope.ServiceProvider.GetRequiredService<IEmailRetryQueueService>();
                    (delay, pause) = await queue.ProcessNextAsync(stoppingToken);
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    var sqlError = exception as SqlException ?? exception.GetBaseException() as SqlException;
                    _logger.LogWarning(LoggingConstants.EmailRetryWorkerFailureEventId,
                        "Could not process the email retry queue. Error {ErrorType}, SQL error {SqlErrorNumber}. "
                        + "The worker will try again after the recovery delay.",
                        exception.GetType().Name, sqlError?.Number);
                    (delay, pause) = (EmailRetryConstants.IdleRecoveryInterval, true);
                }

                if (pause)
                {
                    await Task.Delay(delay, _clock, stoppingToken);
                }
                else
                {
                    await _signal.WaitAsync(delay, _clock, stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
