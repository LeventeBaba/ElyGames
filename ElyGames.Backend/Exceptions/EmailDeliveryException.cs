using ElyGames.Backend.Internals.EmailDelivery;

namespace ElyGames.Backend.Exceptions;

public sealed class EmailDeliveryException : Exception
{
    public EmailDeliveryFailureKind Kind { get; }
    public EmailDeliveryFailureReason Reason { get; }
    public int? SmtpStatusCode { get; }

    public bool CanRetry => Kind is EmailDeliveryFailureKind.Temporary or EmailDeliveryFailureKind.TransportUnavailable;


    public EmailDeliveryException(string message, EmailDeliveryFailureKind kind = EmailDeliveryFailureKind.Permanent,
        EmailDeliveryFailureReason reason = EmailDeliveryFailureReason.Unspecified, int? smtpStatusCode = null)
        : base(message)
    {
        Kind = kind;
        Reason = reason;
        SmtpStatusCode = smtpStatusCode;
    }
}
