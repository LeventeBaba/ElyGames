namespace ElyGames.Backend.Models;

public sealed record DeviceSessionRefreshToken(byte[] TokenHash, Guid DeviceSessionId, bool IsUsed);
