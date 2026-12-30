using ElyGames.Backend.Internals;

namespace ElyGames.Backend.Models;

public sealed record DeviceSession(Guid Id, Guid DeviceId, int CredentialVersionAtIssue, UserRole RoleAtIssue,
    DateTimeOffset ExpiresAtUtc, DateTimeOffset AbsoluteExpiresAtUtc);
