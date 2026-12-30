namespace ElyGames.Backend.Models;

public sealed record Device(Guid Id, Guid UserId, byte[] KeyThumbprint, DateTimeOffset LastSignedInAtUtc);
