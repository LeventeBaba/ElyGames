using ElyGames.Backend.Internals;

namespace ElyGames.Backend.Models;

public sealed class User
{
    public required Guid Id { get; set; }
    public required string Email { get; set; }
    public required string Username { get; set; }
    public string? PublicUsername { get; set; }
    public required byte[] PasswordHash { get; set; }
    public required byte[] PasswordSalt { get; set; }
    public required UserRole Role { get; set; }
    public required Language Language { get; set; }
    public int CredentialVersion { get; set; }
}