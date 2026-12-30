using ElyGames.Backend.Internals.DeviceSessions;
using ElyGames.Backend.Models;

namespace ElyGames.Backend.Abstractions.Repositories;

public interface IDeviceSessionRepository
{
    Task<IReadOnlyList<DeviceListRow>> ListOwnedDevicesAsync(Guid userId, Guid currentSessionId, DateTimeOffset now,
        CancellationToken ct);
    Task<IReadOnlyList<DeviceSessionListRow>> ListOwnedDeviceSessionsAsync(Guid userId, Guid deviceId, DateTimeOffset now,
        CancellationToken ct);
    Task<bool> DeleteOwnedDeviceAsync(Guid userId, Guid deviceId, CancellationToken ct);
    Task<Guid?> FindOwnedRefreshSessionIdAsync(Guid userId, byte[] digest, CancellationToken ct);
    Task DeleteOwnedSessionsAsync(Guid userId, Guid[] sessionIds, CancellationToken ct);
    Task<bool> LockAccountAsync(Guid userId, CancellationToken ct);
    Task<Device?> FindDeviceAsync(Guid userId, byte[] keyThumbprint, CancellationToken ct);
    Task<Guid?> FindDeviceSessionIdAsync(Guid deviceId, CancellationToken ct);
    Task<int> CountDevicesAsync(Guid userId, CancellationToken ct);
    Task<bool> DeleteOldestInactiveDeviceAsync(Guid userId, CancellationToken ct);
    Task InsertDeviceAsync(Device device, CancellationToken ct);
    Task TouchDeviceAsync(Guid deviceId, DateTimeOffset now, CancellationToken ct);
    Task InsertSessionAsync(DeviceSession session, CancellationToken ct);
    Task<ActiveDeviceSession?> FindActiveSessionAsync(Guid sessionId, DateTimeOffset now, CancellationToken ct);
    Task<DeviceSessionRefreshToken?> FindRefreshTokenAsync(byte[] digest, CancellationToken ct);
    Task<int> CountRefreshTokensAsync(Guid sessionId, CancellationToken ct);
    Task InsertRefreshTokenAsync(DeviceSessionRefreshToken token, CancellationToken ct);
    Task ConsumeRefreshTokenAsync(byte[] digest, CancellationToken ct);
    Task RenewSessionAsync(Guid sessionId, DateTimeOffset expiry, CancellationToken ct);
    Task<bool> TryUseProofAsync(DeviceProof proof, CancellationToken ct);
    Task DeleteSessionAsync(Guid sessionId, CancellationToken ct);
    Task DeleteAccountSessionsAsync(Guid userId, CancellationToken ct);
    Task<Guid[]> FindCleanupAccountsAsync(DateTimeOffset now, DateTimeOffset cutoff, int batchSize, CancellationToken ct);
    Task CleanupAccountAsync(Guid userId, DateTimeOffset now, DateTimeOffset cutoff, CancellationToken ct);
    Task<int> DeleteExpiredProofsAsync(DateTimeOffset now, int batchSize, CancellationToken ct);
}
