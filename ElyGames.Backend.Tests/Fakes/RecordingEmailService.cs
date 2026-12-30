using System.Collections.Concurrent;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Exceptions;
using ElyGames.Backend.Internals.EmailDelivery;

namespace ElyGames.Backend.Tests.Fakes;

internal sealed class RecordingEmailService : IEmailService, IEmailTransportService
{
    private readonly ConcurrentQueue<Email> _attempts = new();

    public string? FailingRecipient { get; set; }

    public EmailDeliveryFailureKind FailureKind { get; set; }
    public EmailDeliveryFailureReason FailureReason { get; set; }
    public int? SmtpStatusCode { get; set; }
    public string FailureMessage { get; set; } = "Simulated SMTP failure.";

    public Func<Email, CancellationToken, Task>? BeforeSendAsync { get; set; }


    public Task SendAsync(Email email, CancellationToken cancellationToken, Guid? userId)
    {
        return SendAsync(email, cancellationToken);
    }


    public async Task SendAsync(Email email, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _attempts.Enqueue(email);
        if (BeforeSendAsync is { } beforeSend)
        {
            await beforeSend(email, cancellationToken);
        }

        if (email.RecipientAddress == FailingRecipient)
        {
            throw new EmailDeliveryException(FailureMessage, FailureKind, FailureReason, SmtpStatusCode);
        }
    }


    public Email[] GetAttempts(string recipientAddress)
    {
        return _attempts.Where(email => email.RecipientAddress == recipientAddress).ToArray();
    }
}
