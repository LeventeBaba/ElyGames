namespace ElyGames.Backend.Requests.Auth;

public sealed class SessionsLogoutRequest
{
    public required IReadOnlyList<Guid> SessionIds { get; init; }
}
