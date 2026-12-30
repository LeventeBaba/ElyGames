namespace ElyGames.Backend.Internals.DeviceSessions;

public sealed record ActiveDeviceSession(Guid Id, Guid UserId, Guid DeviceId, byte[] KeyThumbprint, int CredentialVersion,
    UserRole Role, DateTimeOffset AbsoluteExpiresAtUtc);
