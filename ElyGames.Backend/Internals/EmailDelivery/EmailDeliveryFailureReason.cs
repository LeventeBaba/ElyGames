namespace ElyGames.Backend.Internals.EmailDelivery;

public enum EmailDeliveryFailureReason
{
    Unspecified,
    InvalidConfiguration,
    InvalidAddress,
    AuthenticationFailed,
    SecurityNegotiationFailed,
    SmtpRejected,
    TransportUnavailable,
    Timeout,
    Expired
}
