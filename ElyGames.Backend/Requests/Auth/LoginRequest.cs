namespace ElyGames.Backend.Requests.Auth;

public sealed class LoginRequest
{
    public required string EmailAddress { get; init; }
    public required byte[] PasswordSHA512 { get; init; }
}