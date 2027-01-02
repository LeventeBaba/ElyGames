namespace ElyGames.Backend.Responses.Users;

public sealed record UserPrivateInfoResponse(
    string EmailAddress, string Username, string? PublicUsername, string Role, string Language);
