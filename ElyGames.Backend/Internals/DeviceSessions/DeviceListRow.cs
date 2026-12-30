namespace ElyGames.Backend.Internals.DeviceSessions;

public sealed record DeviceListRow(Guid DeviceId, DateTimeOffset LastSignedInAtUtc, int ActiveSessionCount,
    bool IsCurrentDevice);
