namespace ElyGames.Backend.Responses.Devices;

public sealed record DeviceResponse(Guid DeviceId, DateTimeOffset LastSignedInAtUtc, int ActiveSessionCount,
    bool IsCurrentDevice);
