namespace ElyGames.Backend.Responses.Devices;

public sealed record UserSessionResponse(Guid SessionId, DateTimeOffset ExpiresAtUtc, DateTimeOffset AbsoluteExpiresAtUtc,
    bool IsCurrentSession);
