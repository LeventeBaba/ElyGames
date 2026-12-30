using ElyGames.Backend.Requests.Auth;
using ElyGames.Backend.Internals.DeviceSessions;

namespace ElyGames.Backend.Abstractions.Services.Core;

public interface IAuthService
{
    Task<IssuedAuthSession?> RegisterAsync(RegistrationRequest request, DeviceProof proof, CancellationToken cancellationToken);

    Task<IssuedAuthSession?> LoginAsync(LoginRequest request, DeviceProof proof, CancellationToken cancellationToken);

    Task<IssuedAuthSession?> VerifyEmailAsync(Guid userId, Guid sessionId, string code, DeviceProof proof, CancellationToken cancellationToken);

    Task SendPasswordResetEmailAsync(string emailAddress, CancellationToken cancellationToken);

    Task<bool> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken);
}
