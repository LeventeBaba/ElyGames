using ElyGames.Backend.Responses.Auth;

namespace ElyGames.Backend.Internals.DeviceSessions;

public sealed record IssuedAuthSession(AuthResponse Response, string RefreshToken, DateTimeOffset RefreshExpiresAt, Guid DeviceId);
