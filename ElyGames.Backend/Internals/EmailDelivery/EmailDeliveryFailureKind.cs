namespace ElyGames.Backend.Internals.EmailDelivery;

public enum EmailDeliveryFailureKind
{
    Permanent,
    Temporary,
    TransportUnavailable
}
