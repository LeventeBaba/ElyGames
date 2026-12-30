using System.Security.Cryptography;
using System.Text.Json;
using ElyGames.Backend.Abstractions.Repositories;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Exceptions;
using ElyGames.Backend.Internals.EmailDelivery;
using ElyGames.Backend.Models;
using Microsoft.AspNetCore.DataProtection;

namespace ElyGames.Backend.Services.Core;

public sealed class EmailRetryQueueService : IEmailRetryQueueService
{
    private readonly IEmailRetryQueueRepository _emailRetryQueueRepository;
    private readonly IEmailTransportService _emailTransportService;
    private readonly IDataProtector _protector;
    private readonly EmailRetrySignal _signal;
    private readonly TimeProvider _clock;
    private readonly ILogger<EmailRetryQueueService> _logger;


    public EmailRetryQueueService(
        IEmailRetryQueueRepository emailRetryQueueRepository,
        IEmailTransportService emailTransportService,
        IDataProtectionProvider dataProtectionProvider,
        EmailRetrySignal signal,
        TimeProvider clock,
        ILogger<EmailRetryQueueService> logger)
    {
        _emailRetryQueueRepository = emailRetryQueueRepository;
        _emailTransportService = emailTransportService;
        _protector = dataProtectionProvider.CreateProtector("ElyGames.EmailRetryQueue.Message.v1");
        _signal = signal;
        _clock = clock;
        _logger = logger;
    }




    public async Task<bool> TryEnqueueAsync(Email email, Guid? userId, CancellationToken cancellationToken)
    {
        var now = _clock.GetUtcNow();
        var nextAttemptAt = now.Add(EmailRetryConstants.RetryInterval);
        if (email.ExpiresAt <= nextAttemptAt)
        {
            return false;
        }

        var payload = JsonSerializer.SerializeToUtf8Bytes(email, EmailRetryPayloadJsonContext.Default.Email);
        var item = new EmailRetryQueueItem
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            ProtectedMessage = _protector.Protect(payload),
            CreatedAt = now,
            LastTriedSendingAt = now,
            NextAttemptAt = nextAttemptAt,
            ExpiresAt = email.ExpiresAt
        };

        if (!await _emailRetryQueueRepository.TryEnqueueAsync(item, cancellationToken))
        {
            return false;
        }

        _signal.Notify();
        return true;
    }


    public async Task<(TimeSpan Delay, bool PauseForTransportFailure)> ProcessNextAsync(CancellationToken cancellationToken)
    {
        var item = await _emailRetryQueueRepository.TryClaimNextAsync(_clock.GetUtcNow(), cancellationToken);
        if (item?.LeaseId is not { } leaseId)
        {
            var now = _clock.GetUtcNow();
            var wakeAt = await _emailRetryQueueRepository.GetNextWakeAtAsync(now, cancellationToken);
            var recoveryAt = now.Add(EmailRetryConstants.IdleRecoveryInterval);
            return (wakeAt is { } next && next < recoveryAt ? next - now : EmailRetryConstants.IdleRecoveryInterval, false);
        }

        var message = ReadMessage(item, out var errorType);
        if (message is null)
        {
            if (await _emailRetryQueueRepository.DeleteClaimAsync(item.Id, leaseId, cancellationToken))
            {
                _logger.LogWarning(LoggingConstants.EmailRetryDiscardedEventId,
                    "Discarded email retry {RetryId}. Reason {FailureReason}, error {ErrorType}.",
                    item.Id, "UnreadablePayload", errorType);
            }

            return (TimeSpan.Zero, false);
        }

        var remaining = message.ExpiresAt - _clock.GetUtcNow();
        if (remaining <= TimeSpan.Zero)
        {
            if (await _emailRetryQueueRepository.DeleteClaimAsync(item.Id, leaseId, cancellationToken))
            {
                _logger.LogWarning(LoggingConstants.EmailRetryDiscardedEventId,
                    "Discarded email retry {RetryId}. Reason {FailureReason}.", item.Id, EmailDeliveryFailureReason.Expired);
            }

            return (TimeSpan.Zero, false);
        }

        var sendTimeout = remaining is { } lifetime && lifetime < EmailRetryConstants.SendTimeout
            ? lifetime
            : EmailRetryConstants.SendTimeout;
        using var deadline = new CancellationTokenSource(sendTimeout, _clock);
        using var send = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            await _emailTransportService.SendAsync(message, send.Token);
        }
        catch (EmailDeliveryException failure)
        {
            return await HandleFailureAsync(item, leaseId, failure.Kind, failure.Reason, failure.SmtpStatusCode,
                cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            var expired = message.ExpiresAt <= _clock.GetUtcNow();
            return await HandleFailureAsync(item, leaseId,
                expired ? EmailDeliveryFailureKind.Permanent : EmailDeliveryFailureKind.TransportUnavailable,
                expired ? EmailDeliveryFailureReason.Expired : EmailDeliveryFailureReason.Timeout, null, cancellationToken);
        }

        await _emailRetryQueueRepository.DeleteClaimAsync(item.Id, leaseId, cancellationToken);
        return (TimeSpan.Zero, false);
    }


    private async Task<(TimeSpan Delay, bool PauseForTransportFailure)> HandleFailureAsync(
        EmailRetryQueueItem item, Guid leaseId, EmailDeliveryFailureKind kind, EmailDeliveryFailureReason reason,
        int? smtpStatusCode, CancellationToken cancellationToken)
    {
        var nextAttemptAt = _clock.GetUtcNow().Add(EmailRetryConstants.RetryInterval);
        string? discardOutcome = null;
        if (kind == EmailDeliveryFailureKind.Permanent)
        {
            discardOutcome = reason == EmailDeliveryFailureReason.Expired ? "ExpiredDuringAttempt" : "PermanentFailure";
        }
        else if (item.RetryCount >= EmailRetryConstants.MaximumRetries)
        {
            discardOutcome = "RetryLimitReached";
        }
        else if (item.ExpiresAt <= nextAttemptAt)
        {
            discardOutcome = "ExpiresBeforeNextAttempt";
        }

        var saved = discardOutcome is null
            ? await _emailRetryQueueRepository.RescheduleClaimAsync(item.Id, leaseId, nextAttemptAt, cancellationToken)
            : await _emailRetryQueueRepository.DeleteClaimAsync(item.Id, leaseId, cancellationToken);
        var outcome = saved ? discardOutcome ?? "Rescheduled" : "LeaseLost";
        DateTimeOffset? scheduledAt = saved && discardOutcome is null ? nextAttemptAt : null;

        _logger.LogWarning(LoggingConstants.EmailRetryFailureEventId,
            "Email retry {RetryId} failed on attempt {Attempt}/{MaximumAttempts}. Outcome {Outcome}, kind {FailureKind}, "
            + "reason {FailureReason}, SMTP status {SmtpStatusCode}, next attempt {NextAttemptAt:O}.",
            item.Id, item.RetryCount, EmailRetryConstants.MaximumRetries, outcome, kind, reason, smtpStatusCode, scheduledAt);

        return kind == EmailDeliveryFailureKind.TransportUnavailable
            ? (EmailRetryConstants.RetryInterval, true)
            : (TimeSpan.Zero, false);
    }


    private Email? ReadMessage(EmailRetryQueueItem item, out string? errorType)
    {
        try
        {
            var message = JsonSerializer.Deserialize(_protector.Unprotect(item.ProtectedMessage),
                EmailRetryPayloadJsonContext.Default.Email);
            errorType = message is null ? "NullPayload" : null;
            return message;
        }
        catch (Exception exception) when (exception is CryptographicException or JsonException)
        {
            errorType = exception.GetType().Name;
            return null;
        }
    }
}
