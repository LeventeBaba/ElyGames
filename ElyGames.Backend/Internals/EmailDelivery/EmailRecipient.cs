namespace ElyGames.Backend.Internals.EmailDelivery;

public sealed class EmailRecipient
{
    public required string EmailAddress { get; init; }
    public required Language Language { get; init; }
    public int CredentialVersion { get; init; }
}
