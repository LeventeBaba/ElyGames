namespace ElyGames.Backend.Internals.DeviceSessions;

public sealed record DeviceProof(byte[] KeyThumbprint, byte[] ReplayKey, DateTimeOffset ExpiresAt);
