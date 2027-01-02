using ElyGames.Backend.Internals;

namespace ElyGames.Backend.Models;

public sealed class UserSecurityAction
{
    public required Guid Id { get; init; }
    public required Guid UserId { get; init; }
    public required SecurityActionType Type { get; init; }
    public required DateTimeOffset OccurredAtUtc { get; init; }
    public string? Description { get; init; }
    public Guid? DeviceId { get; init; }
}
