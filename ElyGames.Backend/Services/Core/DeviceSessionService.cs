using System.Security.Cryptography;
using ElyGames.Backend.Abstractions.Persistence;
using ElyGames.Backend.Abstractions.Repositories;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Exceptions;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.DeviceSessions;
using ElyGames.Backend.Models;
using ElyGames.Backend.Responses.Auth;
using ElyGames.Backend.Responses.Devices;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.SqlClient;

namespace ElyGames.Backend.Services.Core;

public sealed class DeviceSessionService : IDeviceSessionService
{
    private readonly IUnitOfWork _uow;
    private readonly IDeviceSessionRepository _repository;
    private readonly IJwtService _jwtService;
    private readonly DeviceSessionOptions _options;
    private readonly TimeProvider _clock;
    private readonly ILogger<DeviceSessionService> _logger;


    public DeviceSessionService(IUnitOfWork uow, IDeviceSessionRepository repository, IJwtService jwtService,
        DeviceSessionOptions options, TimeProvider clock, ILogger<DeviceSessionService> logger)
    {
        _uow = uow;
        _repository = repository;
        _jwtService = jwtService;
        _options = options;
        _clock = clock;
        _logger = logger;
    }




    public async Task<UserDevicesResponse> GetOwnDevicesAsync(Guid userId, Guid currentSessionId, CancellationToken ct)
    {
        var devices = await _repository.ListOwnedDevicesAsync(userId, currentSessionId, _clock.GetUtcNow(), ct);
        return new UserDevicesResponse(devices.Select(row => new DeviceResponse(row.DeviceId, row.LastSignedInAtUtc,
            row.ActiveSessionCount, row.IsCurrentDevice)).ToArray());
    }


    public async Task<IReadOnlyList<UserSessionResponse>?> GetOwnDeviceSessionsAsync(Guid userId, Guid deviceId,
        Guid currentSessionId, CancellationToken ct)
    {
        var rows = await _repository.ListOwnedDeviceSessionsAsync(userId, deviceId, _clock.GetUtcNow(), ct);
        if (rows.Count == 0)
        {
            return null;
        }

        return rows.Where(row => row.SessionId.HasValue)
            .Select(row => new UserSessionResponse(row.SessionId!.Value, row.ExpiresAtUtc!.Value,
                row.AbsoluteExpiresAtUtc!.Value, row.SessionId == currentSessionId))
            .ToArray();
    }


    public Task<DeviceDeletionStatus> DeleteOwnDeviceAsync(Guid userId, Guid currentSessionId, Guid deviceId,
        DeviceProof proof, CancellationToken ct)
    {
        return WithManagementProofAsync(userId, currentSessionId, proof, async caller =>
        {
            if (caller.DeviceId == deviceId)
            {
                return DeviceDeletionStatus.CurrentDevice;
            }

            return await _repository.DeleteOwnedDeviceAsync(userId, deviceId, ct)
                ? DeviceDeletionStatus.Deleted
                : DeviceDeletionStatus.NotFound;
        }, ct);
    }


    public Task<bool> LogoutBySessionIdsAsync(Guid userId, Guid currentSessionId, IReadOnlyList<Guid> sessionIds,
        string? refreshToken, DeviceProof proof, CancellationToken ct)
    {
        var selection = sessionIds.Distinct().ToArray();
        return WithManagementProofAsync(userId, currentSessionId, proof, async _ =>
        {
            var cookieSessionId = Digest(refreshToken) is { } digest
                ? await _repository.FindOwnedRefreshSessionIdAsync(userId, digest, ct)
                : null;
            if (selection.Length == 0)
            {
                await _repository.DeleteAccountSessionsAsync(userId, ct);
                return cookieSessionId.HasValue;
            }

            await _repository.DeleteOwnedSessionsAsync(userId, selection, ct);
            return cookieSessionId is { } sessionId && selection.Contains(sessionId);
        }, ct);
    }


    public async Task<IssuedAuthSession> OpenAsync(SessionAccount account, DeviceProof proof, CancellationToken ct)
    {
        // Registration, login, and verification already hold the account lock in their transaction.
        await UseProofAsync(proof, ct);
        var now = _clock.GetUtcNow();
        await _repository.CleanupAccountAsync(account.Id, now, now - _options.InactiveDeviceRetention, ct);
        var device = await _repository.FindDeviceAsync(account.Id, proof.KeyThumbprint, ct);
        if (device is null)
        {
            if (await _repository.CountDevicesAsync(account.Id, ct) >= _options.DeviceLimit
                && !await _repository.DeleteOldestInactiveDeviceAsync(account.Id, ct))
            {
                throw new DeviceLimitReachedException();
            }

            device = new Device(Guid.NewGuid(), account.Id, proof.KeyThumbprint, now);
            await _repository.InsertDeviceAsync(device, ct);
        }
        else
        {
            if (await _repository.FindDeviceSessionIdAsync(device.Id, ct) is { } previous)
            {
                await _repository.DeleteSessionAsync(previous, ct);
            }

            await _repository.TouchDeviceAsync(device.Id, now, ct);
        }

        var session = new DeviceSession(Guid.NewGuid(), device.Id, account.CredentialVersion, account.Role,
            now + _options.IdleLifetime, now + _options.AbsoluteLifetime);
        await _repository.InsertSessionAsync(session, ct);
        return await IssueAsync(account, session.Id, session.ExpiresAtUtc, ct);
    }


    public async Task RequireBoundSessionAsync(Guid userId, Guid sessionId, DeviceProof proof, CancellationToken ct)
    {
        await FindBoundSessionAsync(userId, sessionId, proof, ct);
    }


    public Task DeleteAccountSessionsAsync(Guid userId, CancellationToken ct)
    {
        return _repository.DeleteAccountSessionsAsync(userId, ct);
    }


    public async Task<bool> IsAccessAllowedAsync(Guid userId, Guid sessionId, UserRole role, int version, CancellationToken ct)
    {
        try
        {
            var session = await _repository.FindActiveSessionAsync(sessionId, _clock.GetUtcNow(), ct);
            return session is not null && session.UserId == userId && session.Role == role
                && session.CredentialVersion == version;
        }
        catch (SqlException exception)
        {
            throw new SessionStoreUnavailableException(exception);
        }
    }


    public Task<IssuedAuthSession?> RefreshAsync(string? refreshToken, DeviceProof proof, CancellationToken ct)
    {
        return WithRefreshSessionAsync<IssuedAuthSession?>(refreshToken, proof, async (session, token) =>
        {
            if (token.IsUsed || await _repository.CountRefreshTokensAsync(session.Id, ct) >= _options.RefreshTokenLimit)
            {
                await _repository.DeleteSessionAsync(session.Id, ct);
                return null;
            }

            var expiry = _clock.GetUtcNow() + _options.IdleLifetime;
            if (expiry > session.AbsoluteExpiresAtUtc)
            {
                expiry = session.AbsoluteExpiresAtUtc;
            }

            await _repository.ConsumeRefreshTokenAsync(token.TokenHash, ct);
            await _repository.RenewSessionAsync(session.Id, expiry, ct);
            return await IssueAsync(new SessionAccount(session.UserId, session.CredentialVersion, session.Role),
                session.Id, expiry, ct);
        }, ct);
    }


    public Task<bool> LogoutAsync(Guid userId, Guid sessionId, string? refreshToken, CancellationToken ct)
    {
        return InTransactionAsync(async () =>
        {
            if (!await _repository.LockAccountAsync(userId, ct))
            {
                return false;
            }

            var session = await _repository.FindActiveSessionAsync(sessionId, _clock.GetUtcNow(), ct);
            if (session?.UserId != userId)
            {
                return false;
            }

            var clearCookie = false;
            if (Digest(refreshToken) is { } digest)
            {
                var token = await _repository.FindRefreshTokenAsync(digest, ct);
                clearCookie = token?.DeviceSessionId == sessionId;
            }

            await _repository.DeleteSessionAsync(sessionId, ct);
            return clearCookie;
        }, ct);
    }


    public Task<bool> LogoutWithRefreshAsync(string? refreshToken, DeviceProof proof, CancellationToken ct)
    {
        return WithRefreshSessionAsync<bool>(refreshToken, proof, async (session, token) =>
        {
            if (token.IsUsed)
            {
                return false;
            }

            await _repository.DeleteSessionAsync(session.Id, ct);
            return true;
        }, ct);
    }


    public async Task CleanUpAsync(CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        var cutoff = now - _options.InactiveDeviceRetention;
        while (await _repository.DeleteExpiredProofsAsync(now, DeviceSessionConstants.CleanupBatchSize, ct)
            == DeviceSessionConstants.CleanupBatchSize)
        {
            ct.ThrowIfCancellationRequested();
        }

        while (true)
        {
            var accounts = await _repository.FindCleanupAccountsAsync(now, cutoff, DeviceSessionConstants.CleanupBatchSize, ct);
            foreach (var userId in accounts)
            {
                await InTransactionAsync(async () =>
                {
                    if (await _repository.LockAccountAsync(userId, ct))
                    {
                        await _repository.CleanupAccountAsync(userId, now, cutoff, ct);
                    }

                    return true;
                }, ct);
            }

            if (accounts.Length < DeviceSessionConstants.CleanupBatchSize)
            {
                return;
            }
        }
    }


    private Task<T> WithManagementProofAsync<T>(Guid userId, Guid sessionId, DeviceProof proof,
        Func<ActiveDeviceSession, Task<T>> operation, CancellationToken ct)
    {
        return InTransactionAsync(async () =>
        {
            if (!await _repository.LockAccountAsync(userId, ct))
            {
                throw new DeviceProofRejectedException();
            }

            var caller = await FindBoundSessionAsync(userId, sessionId, proof, ct);
            await UseProofAsync(proof, ct);
            return await operation(caller);
        }, ct);
    }


    private async Task<ActiveDeviceSession> FindBoundSessionAsync(Guid userId, Guid sessionId, DeviceProof proof,
        CancellationToken ct)
    {
        var session = await _repository.FindActiveSessionAsync(sessionId, _clock.GetUtcNow(), ct);
        if (session?.UserId != userId || !CryptographicOperations.FixedTimeEquals(session.KeyThumbprint, proof.KeyThumbprint))
        {
            throw new DeviceProofRejectedException();
        }

        return session;
    }


    private async Task<T> WithRefreshSessionAsync<T>(string? refreshToken, DeviceProof proof,
        Func<ActiveDeviceSession, DeviceSessionRefreshToken, Task<T>> operation, CancellationToken ct)
    {
        if (Digest(refreshToken) is not { } digest)
        {
            return default!;
        }

        // Resolve the account before taking locks. Re-read all credentials and state after taking its lock.
        DeviceSessionRefreshToken? observed;
        ActiveDeviceSession? observedSession;
        try
        {
            observed = await _repository.FindRefreshTokenAsync(digest, ct);
            observedSession = observed is null
                ? null
                : await _repository.FindActiveSessionAsync(observed.DeviceSessionId, _clock.GetUtcNow(), ct);
        }
        catch (SqlException exception)
        {
            throw new SessionStoreUnavailableException(exception);
        }

        if (observedSession is null || !CryptographicOperations.FixedTimeEquals(observedSession.KeyThumbprint, proof.KeyThumbprint))
        {
            return default!;
        }

        return await InTransactionAsync(async () =>
        {
            if (!await _repository.LockAccountAsync(observedSession.UserId, ct))
            {
                return default!;
            }

            var current = await _repository.FindRefreshTokenAsync(digest, ct);
            var session = await _repository.FindActiveSessionAsync(observedSession.Id, _clock.GetUtcNow(), ct);
            if (current?.DeviceSessionId != observedSession.Id || session is null || session.UserId != observedSession.UserId
                || !CryptographicOperations.FixedTimeEquals(session.KeyThumbprint, proof.KeyThumbprint))
            {
                return default!;
            }

            await UseProofAsync(proof, ct);
            // A replay of the exact proof fails above; only a fresh proof can reach token-reuse handling.
            return await operation(session, current);
        }, ct);
    }


    private async Task UseProofAsync(DeviceProof proof, CancellationToken ct)
    {
        if (proof.ExpiresAt <= _clock.GetUtcNow() || !await _repository.TryUseProofAsync(proof, ct))
        {
            throw new DeviceProofRejectedException();
        }
    }


    private async Task<IssuedAuthSession> IssueAsync(SessionAccount account, Guid sessionId, DateTimeOffset expiry,
        CancellationToken ct)
    {
        var secret = RandomNumberGenerator.GetBytes(DeviceSessionConstants.SecretSize);
        await _repository.InsertRefreshTokenAsync(new DeviceSessionRefreshToken(SHA256.HashData(secret), sessionId, false), ct);
        var (accessToken, accessExpires) = _jwtService.CreateAccessToken(account.Id, sessionId, account.Role,
            account.CredentialVersion, expiry);
        return new IssuedAuthSession(new AuthResponse(accessToken, accessExpires), WebEncoders.Base64UrlEncode(secret), expiry);
    }


    private byte[]? Digest(string? token)
    {
        if (token is not { Length: 43 })
        {
            return null;
        }

        try
        {
            var secret = WebEncoders.Base64UrlDecode(token);
            return secret.Length == DeviceSessionConstants.SecretSize && WebEncoders.Base64UrlEncode(secret) == token
                ? SHA256.HashData(secret)
                : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }


    private async Task<T> InTransactionAsync<T>(Func<Task<T>> operation, CancellationToken ct)
    {
        try
        {
            await _uow.BeginTransactionAsync(cancellationToken: ct);
            var result = await operation();
            // The caller can deliberately return an unauthorized result after deleting a compromised session.
            await _uow.CommitAsync(ct);
            return result;
        }
        catch (Exception exception)
        {
            if (_uow.Transaction?.Connection is not null)
            {
                try
                {
                    await _uow.RollbackAsync();
                }
                catch (Exception rollbackError)
                {
                    _logger.LogError(rollbackError, "Could not roll back a device-session transaction.");
                }
            }

            if (exception is SqlException sql)
            {
                throw new SessionStoreUnavailableException(sql);
            }

            throw;
        }
    }
}
