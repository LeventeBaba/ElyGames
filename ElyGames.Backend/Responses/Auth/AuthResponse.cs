namespace ElyGames.Backend.Responses.Auth;

public sealed record AuthResponse(string AccessToken, DateTimeOffset ExpiresAt);
