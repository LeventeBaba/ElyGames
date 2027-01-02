using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.DeviceSessions;
using ElyGames.Backend.Responses.Auth;
using ElyGames.Backend.Responses.Devices;

namespace ElyGames.Backend.Tests.Fakes;

internal sealed class RecordingDeviceSessionService : IDeviceSessionService
{
    public List<SessionAccount> SessionRequests { get; } = [];


    public Task<UserDevicesResponse> GetOwnDevicesAsync(Guid userId, Guid currentSessionId, CancellationToken ct)
    {
        throw new NotSupportedException();
    }


    public Task<IReadOnlyList<UserSessionResponse>?> GetOwnDeviceSessionsAsync(Guid userId, Guid deviceId,
        Guid currentSessionId, CancellationToken ct)
    {
        throw new NotSupportedException();
    }


    public Task<DeviceDeletionStatus> DeleteOwnDeviceAsync(Guid userId, Guid currentSessionId, Guid deviceId,
        DeviceProof proof, CancellationToken ct)
    {
        throw new NotSupportedException();
    }


    public Task<bool> LogoutBySessionIdsAsync(Guid userId, Guid currentSessionId, IReadOnlyList<Guid> sessionIds,
        string? refreshToken, DeviceProof proof, CancellationToken ct)
    {
        throw new NotSupportedException();
    }


    public Task<IssuedAuthSession> OpenAsync(SessionAccount account, DeviceProof proof, CancellationToken ct)
    {
        SessionRequests.Add(account);
        return Task.FromResult(new IssuedAuthSession(new AuthResponse("unit-test-token", DateTimeOffset.UnixEpoch),
            "unit-test-refresh", DateTimeOffset.UnixEpoch, Guid.NewGuid()));
    }


    public Task RequireBoundSessionAsync(Guid userId, Guid sessionId, DeviceProof proof, CancellationToken ct)
    {
        return Task.CompletedTask;
    }


    public Task DeleteAccountSessionsAsync(Guid userId, CancellationToken ct)
    {
        return Task.CompletedTask;
    }


    public Task<bool> IsAccessAllowedAsync(Guid userId, Guid sessionId, UserRole role, int version, CancellationToken ct)
    {
        throw new NotSupportedException();
    }


    public Task<IssuedAuthSession?> RefreshAsync(string? refreshToken, DeviceProof proof, CancellationToken ct)
    {
        throw new NotSupportedException();
    }


    public Task<bool> LogoutAsync(Guid userId, Guid sessionId, string? refreshToken, CancellationToken ct)
    {
        throw new NotSupportedException();
    }


    public Task<bool> LogoutWithRefreshAsync(string? refreshToken, DeviceProof proof, CancellationToken ct)
    {
        throw new NotSupportedException();
    }


    public Task CleanUpAsync(CancellationToken ct)
    {
        throw new NotSupportedException();
    }
}
