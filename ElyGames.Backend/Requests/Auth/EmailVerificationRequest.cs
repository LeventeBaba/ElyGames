namespace ElyGames.Backend.Requests.Auth;

public class EmailVerificationRequest
{
    public required string VerificationCode { get; set; }
}