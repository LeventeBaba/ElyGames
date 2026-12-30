namespace ElyGames.Backend.Internals.DeviceSessions;

public sealed record SessionAccount(Guid Id, int CredentialVersion, UserRole Role);
