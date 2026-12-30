using System.Net.Sockets;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Exceptions;
using ElyGames.Backend.Internals.EmailDelivery;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace ElyGames.Backend.Services.Core;

public sealed class EmailService : IEmailTransportService
{
    private readonly EmailOptions _options;


    public EmailService(IOptions<EmailOptions> options)
    {
        _options = options.Value;
    }




    public async Task SendAsync(Email email, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.SmtpHost) || _options.SmtpPort is < 1 or > 65535
            || !_options.UseTls || string.IsNullOrWhiteSpace(_options.SmtpUsername)
            || string.IsNullOrWhiteSpace(_options.Token) || string.IsNullOrWhiteSpace(_options.SenderAddress))
        {
            throw new EmailDeliveryException(
                "SMTP delivery requires a host, port, STARTTLS, sender, username, and Email:Token.",
                reason: EmailDeliveryFailureReason.InvalidConfiguration);
        }

        if (!MailboxAddress.TryParse(_options.SenderAddress, out var sender))
        {
            throw new EmailDeliveryException("SMTP delivery requires a valid sender address.",
                reason: EmailDeliveryFailureReason.InvalidConfiguration);
        }

        if (!MailboxAddress.TryParse(email.RecipientAddress, out var recipient))
        {
            throw new EmailDeliveryException("SMTP delivery requires a valid recipient address.",
                reason: EmailDeliveryFailureReason.InvalidAddress);
        }

        var message = new MimeMessage
        {
            Subject = email.Subject,
            MessageId = email.MessageId,
            Body = new TextPart("html") { Text = email.HtmlBody }
        };
        message.From.Add(new MailboxAddress(_options.SenderName, sender.Address));
        message.To.Add(recipient);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(EmailRetryConstants.SendTimeout);
        using var smtp = new SmtpClient();
        try
        {
            await smtp.ConnectAsync(_options.SmtpHost, _options.SmtpPort, SecureSocketOptions.StartTls, timeout.Token);
            await smtp.AuthenticateAsync(_options.SmtpUsername, _options.Token.Trim(), timeout.Token);
            await smtp.SendAsync(FormatOptions.Default, new SmtpSendRequest(message), timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new EmailDeliveryException("SMTP delivery timed out.", EmailDeliveryFailureKind.TransportUnavailable,
                EmailDeliveryFailureReason.Timeout);
        }
        catch (SmtpCommandException exception)
        {
            var statusCode = (int)exception.StatusCode;
            var kind = statusCode switch
            {
                421 => EmailDeliveryFailureKind.TransportUnavailable,
                >= 400 and < 500 => EmailDeliveryFailureKind.Temporary,
                _ => EmailDeliveryFailureKind.Permanent
            };
            var reason = statusCode == 535
                ? EmailDeliveryFailureReason.AuthenticationFailed
                : EmailDeliveryFailureReason.SmtpRejected;
            throw new EmailDeliveryException($"SMTP delivery failed (status {statusCode}).", kind, reason, statusCode);
        }
        catch (Exception exception) when (exception is AuthenticationException
            or MailKit.ServiceNotAuthenticatedException)
        {
            throw new EmailDeliveryException("SMTP authentication failed.",
                reason: EmailDeliveryFailureReason.AuthenticationFailed);
        }
        catch (Exception exception) when (exception is System.Security.Authentication.AuthenticationException
            or SslHandshakeException or NotSupportedException)
        {
            throw new EmailDeliveryException("SMTP security negotiation failed.",
                reason: EmailDeliveryFailureReason.SecurityNegotiationFailed);
        }
        catch (Exception exception) when (exception is IOException or SocketException or MailKit.ServiceNotConnectedException)
        {
            throw new EmailDeliveryException($"SMTP delivery failed ({exception.GetType().Name}).",
                EmailDeliveryFailureKind.TransportUnavailable, EmailDeliveryFailureReason.TransportUnavailable);
        }
        catch (SmtpUtf8AddressException)
        {
            throw new EmailDeliveryException("SMTP delivery failed because an address could not be encoded.",
                reason: EmailDeliveryFailureReason.InvalidAddress);
        }

        // SMTP already accepted the message. Closing the connection cannot change that outcome.
        try
        {
            await smtp.DisconnectAsync(true, timeout.Token);
        }
        catch (Exception exception) when (exception is IOException or SocketException or OperationCanceledException
            or SmtpCommandException)
        {
        }
    }
}
