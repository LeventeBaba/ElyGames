using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.DeviceSessions;
using ElyGames.Backend.Responses.Devices;

namespace ElyGames.Backend.Abstractions.Services.Core;

public interface IDeviceSessionService
{
    Task<UserDevicesResponse> GetOwnDevicesAsync(Guid userId, Guid currentSessionId, CancellationToken ct);
    Task<IReadOnlyList<UserSessionResponse>?> GetOwnDeviceSessionsAsync(Guid userId, Guid deviceId, Guid currentSessionId,
        CancellationToken ct);
    Task<DeviceDeletionStatus> DeleteOwnDeviceAsync(Guid userId, Guid currentSessionId, Guid deviceId, DeviceProof proof,
        CancellationToken ct);
    Task<bool> LogoutBySessionIdsAsync(Guid userId, Guid currentSessionId, IReadOnlyList<Guid> sessionIds,
        string? refreshToken, DeviceProof proof, CancellationToken ct);
    Task<IssuedAuthSession> OpenAsync(SessionAccount account, DeviceProof proof, CancellationToken ct);
    Task RequireBoundSessionAsync(Guid userId, Guid sessionId, DeviceProof proof, CancellationToken ct);
    Task DeleteAccountSessionsAsync(Guid userId, CancellationToken ct);
    Task<bool> IsAccessAllowedAsync(Guid userId, Guid sessionId, UserRole role, int version, CancellationToken ct);
    Task<IssuedAuthSession?> RefreshAsync(string? refreshToken, DeviceProof proof, CancellationToken ct);
    Task<bool> LogoutAsync(Guid userId, Guid sessionId, string? refreshToken, CancellationToken ct);
    Task<bool> LogoutWithRefreshAsync(string? refreshToken, DeviceProof proof, CancellationToken ct);
    Task CleanUpAsync(CancellationToken ct);
}
