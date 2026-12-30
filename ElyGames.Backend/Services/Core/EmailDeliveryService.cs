using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Exceptions;
using ElyGames.Backend.Internals.EmailDelivery;
using Microsoft.Data.SqlClient;

namespace ElyGames.Backend.Services.Core;

public sealed class EmailDeliveryService : IEmailService
{
    private readonly IEmailTransportService _emailTransportService;
    private readonly IEmailRetryQueueService _emailRetryQueueService;
    private readonly TimeProvider _clock;
    private readonly ILogger<EmailDeliveryService> _logger;


    public EmailDeliveryService(
        IEmailTransportService emailTransportService,
        IEmailRetryQueueService emailRetryQueueService,
        TimeProvider clock,
        ILogger<EmailDeliveryService> logger)
    {
        _emailTransportService = emailTransportService;
        _emailRetryQueueService = emailRetryQueueService;
        _clock = clock;
        _logger = logger;
    }




    public async Task SendAsync(Email email, CancellationToken cancellationToken, Guid? userId = null)
    {
        if (email.ExpiresAt <= _clock.GetUtcNow())
        {
            var failure = new EmailDeliveryException("The email has expired.", reason: EmailDeliveryFailureReason.Expired);
            LogFailure(failure, "Expired");
            throw failure;
        }

        try
        {
            await _emailTransportService.SendAsync(email, cancellationToken);
        }
        catch (EmailDeliveryException failure) when (failure.CanRetry)
        {
            bool queued;
            // A client disconnect after SMTP fails should not cancel saving the retry.
            using var timeout = new CancellationTokenSource(EmailRetryConstants.SendTimeout, _clock);
            try
            {
                queued = await _emailRetryQueueService.TryEnqueueAsync(email, userId, timeout.Token);
            }
            catch (Exception exception)
            {
                LogFailure(failure, "QueueWriteFailed", exception);
                throw new EmailDeliveryException("SMTP delivery failed and the retry could not be saved.",
                    reason: failure.Reason, smtpStatusCode: failure.SmtpStatusCode);
            }

            LogFailure(failure, queued ? "Queued" : "QueueRejected");
            if (!queued)
            {
                throw;
            }
        }
        catch (EmailDeliveryException failure)
        {
            LogFailure(failure, "PermanentFailure");
            throw;
        }
    }


    private void LogFailure(EmailDeliveryException failure, string outcome, Exception? queueError = null)
    {
        var sqlError = queueError as SqlException ?? queueError?.GetBaseException() as SqlException;
        _logger.LogWarning(LoggingConstants.EmailDeliveryFailureEventId,
            "Initial email delivery failed. Outcome {Outcome}, kind {FailureKind}, reason {FailureReason}, "
            + "SMTP status {SmtpStatusCode}, queue error {ErrorType}, SQL error {SqlErrorNumber}.",
            outcome, failure.Kind, failure.Reason, failure.SmtpStatusCode, queueError?.GetType().Name,
            sqlError?.Number);
    }
}
