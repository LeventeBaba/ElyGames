namespace ElyGames.Backend.Internals;

public sealed class UserPrivateInfo
{
    public required string EmailAddress { get; init; }
    public required string Username { get; init; }
    public string? PublicUsername { get; init; }
    public required UserRole Role { get; init; }
    public required Language Language { get; init; }
}
