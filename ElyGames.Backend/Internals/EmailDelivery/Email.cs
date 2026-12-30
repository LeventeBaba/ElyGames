namespace ElyGames.Backend.Internals.EmailDelivery;

public sealed class Email
{
    public required string RecipientAddress { get; init; }
    public required string Subject { get; init; }
    public required string HtmlBody { get; init; }
    public string MessageId { get; init; } = $"{Guid.NewGuid():N}@elygames.invalid";
    public DateTimeOffset? ExpiresAt { get; init; }
}
