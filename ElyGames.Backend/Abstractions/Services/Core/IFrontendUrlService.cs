namespace ElyGames.Backend.Abstractions.Services.Core;

public interface IFrontendUrlService
{
    Uri CreateEmailVerificationUrl(string code);
    Uri CreatePasswordResetUrl(string code);
}
