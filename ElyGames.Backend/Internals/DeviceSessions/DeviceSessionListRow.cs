namespace ElyGames.Backend.Internals.DeviceSessions;

public sealed record DeviceSessionListRow(Guid? SessionId, DateTimeOffset? ExpiresAtUtc, DateTimeOffset? AbsoluteExpiresAtUtc);
