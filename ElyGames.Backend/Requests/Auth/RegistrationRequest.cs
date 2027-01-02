namespace ElyGames.Backend.Requests.Auth;

public sealed class RegistrationRequest
{
    public required string EmailAddress { get; init; }
    public required string Username { get; init; }
    public string? PublicUsername { get; init; }
    public required byte[] PasswordSHA512 { get; init; }
    public required string Language { get; init; }
}