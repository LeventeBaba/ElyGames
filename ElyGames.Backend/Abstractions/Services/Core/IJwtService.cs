using ElyGames.Backend.Internals;

namespace ElyGames.Backend.Abstractions.Services.Core;

public interface IJwtService
{
    (string AccessToken, DateTimeOffset ExpiresAt) CreateAccessToken(Guid userId, Guid sessionId, UserRole role, int credentialVersion, DateTimeOffset sessionExpiresAt);
}
