using ElyGames.Backend.Abstractions.Persistence;
using ElyGames.Backend.Abstractions.Repositories;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.DeviceSessions;
using ElyGames.Backend.Models;
using Dapper;

namespace ElyGames.Backend.Repositories;

public sealed class DeviceSessionRepository : IDeviceSessionRepository
{
    internal const string DeleteAccountSessionsSql = """
        DELETE r FROM dbo.DeviceSessionRefreshToken AS r
        JOIN dbo.DeviceSession AS s ON s.Id = r.DeviceSessionId
        JOIN dbo.Device AS d ON d.Id = s.DeviceId WHERE d.UserId = @UserId;
        DELETE s FROM dbo.DeviceSession AS s JOIN dbo.Device AS d ON d.Id = s.DeviceId WHERE d.UserId = @UserId;
        """;

    private const string ActiveSessionCondition = """
        s.ExpiresAtUtc > @Now AND s.AbsoluteExpiresAtUtc > @Now
        AND u.CredentialVersion = s.CredentialVersionAtIssue AND u.Role = s.RoleAtIssue
        AND u.Role <> @BannedRole
        """;

    private readonly IUnitOfWork _uow;


    public DeviceSessionRepository(IUnitOfWork uow)
    {
        _uow = uow;
    }




    public Task<IReadOnlyList<DeviceListRow>> ListOwnedDevicesAsync(Guid userId, Guid currentSessionId,
        DateTimeOffset now, CancellationToken ct)
    {
        const string sql = """
            SELECT d.Id AS DeviceId, d.LastSignedInAtUtc, COUNT(s.Id) AS ActiveSessionCount,
                CONVERT(bit, MAX(CASE WHEN s.Id = @CurrentSessionId THEN 1 ELSE 0 END)) AS IsCurrentDevice
            FROM dbo.Device AS d
            JOIN dbo.[User] AS u ON u.Id = d.UserId
            LEFT JOIN dbo.DeviceSession AS s ON s.DeviceId = d.Id AND
            """ + "\n" + ActiveSessionCondition + "\n" + """
            WHERE d.UserId = @UserId
            GROUP BY d.Id, d.LastSignedInAtUtc
            ORDER BY d.LastSignedInAtUtc DESC, d.Id;
            """;
        return ListAsync<DeviceListRow>(sql, new
        {
            UserId = userId, CurrentSessionId = currentSessionId, Now = now, BannedRole = UserRole.BannedUser
        }, ct);
    }


    public Task<IReadOnlyList<DeviceSessionListRow>> ListOwnedDeviceSessionsAsync(Guid userId, Guid deviceId,
        DateTimeOffset now, CancellationToken ct)
    {
        // An owned device contributes a row even when none of its sessions is active.
        const string sql = """
            SELECT s.Id AS SessionId, s.ExpiresAtUtc, s.AbsoluteExpiresAtUtc
            FROM dbo.Device AS d
            JOIN dbo.[User] AS u ON u.Id = d.UserId
            LEFT JOIN dbo.DeviceSession AS s ON s.DeviceId = d.Id AND
            """ + "\n" + ActiveSessionCondition + "\n" + """
            WHERE d.Id = @DeviceId AND d.UserId = @UserId
            ORDER BY s.ExpiresAtUtc, s.Id;
            """;
        return ListAsync<DeviceSessionListRow>(sql, new
        {
            UserId = userId, DeviceId = deviceId, Now = now, BannedRole = UserRole.BannedUser
        }, ct);
    }


    public Task<bool> DeleteOwnedDeviceAsync(Guid userId, Guid deviceId, CancellationToken ct)
    {
        const string sql = """
            DELETE r FROM dbo.DeviceSessionRefreshToken AS r
            JOIN dbo.DeviceSession AS s ON s.Id = r.DeviceSessionId
            JOIN dbo.Device AS d ON d.Id = s.DeviceId WHERE d.UserId = @UserId AND d.Id = @DeviceId;
            DELETE s FROM dbo.DeviceSession AS s
            JOIN dbo.Device AS d ON d.Id = s.DeviceId WHERE d.UserId = @UserId AND d.Id = @DeviceId;
            DELETE FROM dbo.Device WHERE UserId = @UserId AND Id = @DeviceId;
            SELECT CONVERT(bit, @@ROWCOUNT);
            """;
        return SingleAsync<bool>(sql, new { UserId = userId, DeviceId = deviceId }, ct);
    }


    public Task<Guid?> FindOwnedRefreshSessionIdAsync(Guid userId, byte[] digest, CancellationToken ct)
    {
        const string sql = """
            SELECT r.DeviceSessionId FROM dbo.DeviceSessionRefreshToken AS r
            JOIN dbo.DeviceSession AS s ON s.Id = r.DeviceSessionId
            JOIN dbo.Device AS d ON d.Id = s.DeviceId WHERE r.TokenHash = @Digest AND d.UserId = @UserId;
            """;
        return SingleAsync<Guid?>(sql, new { UserId = userId, Digest = digest }, ct);
    }


    public Task DeleteOwnedSessionsAsync(Guid userId, Guid[] sessionIds, CancellationToken ct)
    {
        const string sql = """
            DELETE r FROM dbo.DeviceSessionRefreshToken AS r
            JOIN dbo.DeviceSession AS s ON s.Id = r.DeviceSessionId
            JOIN dbo.Device AS d ON d.Id = s.DeviceId WHERE d.UserId = @UserId AND s.Id IN @SessionIds;
            DELETE s FROM dbo.DeviceSession AS s
            JOIN dbo.Device AS d ON d.Id = s.DeviceId WHERE d.UserId = @UserId AND s.Id IN @SessionIds;
            """;
        return ExecuteAsync(sql, new { UserId = userId, SessionIds = sessionIds }, ct);
    }


    public Task<bool> LockAccountAsync(Guid userId, CancellationToken ct)
    {
        const string sql = """
            SELECT CONVERT(bit, CASE WHEN EXISTS (
                SELECT 1 FROM dbo.[User] WITH (UPDLOCK, HOLDLOCK) WHERE Id = @UserId
            ) THEN 1 ELSE 0 END);
            """;
        return SingleAsync<bool>(sql, new { UserId = userId }, ct);
    }


    public Task<Device?> FindDeviceAsync(Guid userId, byte[] keyThumbprint, CancellationToken ct)
    {
        const string sql = """
            SELECT Id, UserId, KeyThumbprint, LastSignedInAtUtc FROM dbo.Device
            WHERE UserId = @UserId AND KeyThumbprint = @KeyThumbprint;
            """;
        return SingleAsync<Device?>(sql, new { UserId = userId, KeyThumbprint = keyThumbprint }, ct);
    }


    public Task<Guid?> FindDeviceSessionIdAsync(Guid deviceId, CancellationToken ct)
    {
        return SingleAsync<Guid?>("SELECT Id FROM dbo.DeviceSession WHERE DeviceId = @DeviceId;",
            new { DeviceId = deviceId }, ct);
    }


    public Task<int> CountDevicesAsync(Guid userId, CancellationToken ct)
    {
        return SingleAsync<int>("SELECT COUNT(*) FROM dbo.Device WHERE UserId = @UserId;", new { UserId = userId }, ct);
    }


    public Task<bool> DeleteOldestInactiveDeviceAsync(Guid userId, CancellationToken ct)
    {
        const string sql = """
            DELETE FROM dbo.Device WHERE Id = (
                SELECT TOP (1) d.Id FROM dbo.Device AS d
                WHERE d.UserId = @UserId AND NOT EXISTS (SELECT 1 FROM dbo.DeviceSession AS s WHERE s.DeviceId = d.Id)
                ORDER BY d.LastSignedInAtUtc, d.Id
            );
            SELECT CONVERT(bit, @@ROWCOUNT);
            """;
        return SingleAsync<bool>(sql, new { UserId = userId }, ct);
    }


    public Task InsertDeviceAsync(Device device, CancellationToken ct)
    {
        const string sql = """
            INSERT INTO dbo.Device (Id, UserId, KeyThumbprint, LastSignedInAtUtc)
            VALUES (@Id, @UserId, @KeyThumbprint, @LastSignedInAtUtc);
            """;
        return ExecuteAsync(sql, device, ct);
    }


    public Task TouchDeviceAsync(Guid deviceId, DateTimeOffset now, CancellationToken ct)
    {
        return ExecuteAsync("UPDATE dbo.Device SET LastSignedInAtUtc = @Now WHERE Id = @DeviceId;",
            new { DeviceId = deviceId, Now = now }, ct);
    }


    public Task InsertSessionAsync(DeviceSession session, CancellationToken ct)
    {
        const string sql = """
            INSERT INTO dbo.DeviceSession (Id, DeviceId, CredentialVersionAtIssue, RoleAtIssue,
                ExpiresAtUtc, AbsoluteExpiresAtUtc)
            VALUES (@Id, @DeviceId, @CredentialVersionAtIssue, @RoleAtIssue, @ExpiresAtUtc, @AbsoluteExpiresAtUtc);
            """;
        return ExecuteAsync(sql, session, ct);
    }


    public Task<ActiveDeviceSession?> FindActiveSessionAsync(Guid sessionId, DateTimeOffset now, CancellationToken ct)
    {
        const string sql = """
            SELECT s.Id, d.UserId, d.Id AS DeviceId, d.KeyThumbprint, u.CredentialVersion, u.Role, s.AbsoluteExpiresAtUtc
            FROM dbo.DeviceSession AS s
            JOIN dbo.Device AS d ON d.Id = s.DeviceId
            JOIN dbo.[User] AS u ON u.Id = d.UserId
            WHERE s.Id = @SessionId AND
            """ + "\n" + ActiveSessionCondition + ";";
        return SingleAsync<ActiveDeviceSession?>(sql, new { SessionId = sessionId, Now = now,
            BannedRole = UserRole.BannedUser }, ct);
    }


    public Task<DeviceSessionRefreshToken?> FindRefreshTokenAsync(byte[] digest, CancellationToken ct)
    {
        const string sql = """
            SELECT TokenHash, DeviceSessionId, IsUsed FROM dbo.DeviceSessionRefreshToken WHERE TokenHash = @Digest;
            """;
        return SingleAsync<DeviceSessionRefreshToken?>(sql, new { Digest = digest }, ct);
    }


    public Task<int> CountRefreshTokensAsync(Guid sessionId, CancellationToken ct)
    {
        const string sql = "SELECT COUNT(*) FROM dbo.DeviceSessionRefreshToken WHERE DeviceSessionId = @SessionId;";
        return SingleAsync<int>(sql, new { SessionId = sessionId }, ct);
    }


    public Task InsertRefreshTokenAsync(DeviceSessionRefreshToken token, CancellationToken ct)
    {
        const string sql = """
            INSERT INTO dbo.DeviceSessionRefreshToken (TokenHash, DeviceSessionId, IsUsed)
            VALUES (@TokenHash, @DeviceSessionId, @IsUsed);
            """;
        return ExecuteAsync(sql, token, ct);
    }


    public Task ConsumeRefreshTokenAsync(byte[] digest, CancellationToken ct)
    {
        return ExecuteAsync("UPDATE dbo.DeviceSessionRefreshToken SET IsUsed = 1 WHERE TokenHash = @Digest;",
            new { Digest = digest }, ct);
    }


    public Task RenewSessionAsync(Guid sessionId, DateTimeOffset expiry, CancellationToken ct)
    {
        return ExecuteAsync("UPDATE dbo.DeviceSession SET ExpiresAtUtc = @Expiry WHERE Id = @SessionId;",
            new { SessionId = sessionId, Expiry = expiry }, ct);
    }


    public Task<bool> TryUseProofAsync(DeviceProof proof, CancellationToken ct)
    {
        const string sql = """
            INSERT INTO dbo.DeviceProofReplay (ReplayKey, ExpiresAtUtc)
            SELECT @ReplayKey, @ExpiresAt
            WHERE NOT EXISTS (SELECT 1 FROM dbo.DeviceProofReplay WITH (UPDLOCK, HOLDLOCK) WHERE ReplayKey = @ReplayKey);
            SELECT CONVERT(bit, @@ROWCOUNT);
            """;
        return SingleAsync<bool>(sql, proof, ct);
    }


    public Task DeleteSessionAsync(Guid sessionId, CancellationToken ct)
    {
        const string sql = """
            DELETE FROM dbo.DeviceSessionRefreshToken WHERE DeviceSessionId = @SessionId;
            DELETE FROM dbo.DeviceSession WHERE Id = @SessionId;
            """;
        return ExecuteAsync(sql, new { SessionId = sessionId }, ct);
    }


    public Task DeleteAccountSessionsAsync(Guid userId, CancellationToken ct)
    {
        return ExecuteAsync(DeleteAccountSessionsSql, new { UserId = userId }, ct);
    }


    public async Task<Guid[]> FindCleanupAccountsAsync(DateTimeOffset now, DateTimeOffset cutoff, int batchSize, CancellationToken ct)
    {
        const string sql = """
            SELECT TOP (@BatchSize) UserId FROM (
                SELECT d.UserId FROM dbo.DeviceSession AS s JOIN dbo.Device AS d ON d.Id = s.DeviceId
                WHERE s.ExpiresAtUtc <= @Now
                UNION
                SELECT d.UserId FROM dbo.Device AS d WHERE d.LastSignedInAtUtc <= @Cutoff
                AND NOT EXISTS (SELECT 1 FROM dbo.DeviceSession AS s WHERE s.DeviceId = d.Id)
            ) AS accounts ORDER BY UserId;
            """;
        var connection = await _uow.GetOpenConnectionAsync(ct);
        var results = await connection.QueryAsync<Guid>(new CommandDefinition(sql, new
        {
            Now = now, Cutoff = cutoff, BatchSize = batchSize
        }, _uow.Transaction, cancellationToken: ct));
        return results.ToArray();
    }


    public Task CleanupAccountAsync(Guid userId, DateTimeOffset now, DateTimeOffset cutoff, CancellationToken ct)
    {
        const string sql = """
            DELETE r FROM dbo.DeviceSessionRefreshToken AS r
            JOIN dbo.DeviceSession AS s ON s.Id = r.DeviceSessionId JOIN dbo.Device AS d ON d.Id = s.DeviceId
            WHERE d.UserId = @UserId AND s.ExpiresAtUtc <= @Now;
            DELETE s FROM dbo.DeviceSession AS s JOIN dbo.Device AS d ON d.Id = s.DeviceId
            WHERE d.UserId = @UserId AND s.ExpiresAtUtc <= @Now;
            DELETE d FROM dbo.Device AS d WHERE d.UserId = @UserId AND d.LastSignedInAtUtc <= @Cutoff
            AND NOT EXISTS (SELECT 1 FROM dbo.DeviceSession AS s WHERE s.DeviceId = d.Id);
            """;
        return ExecuteAsync(sql, new { UserId = userId, Now = now, Cutoff = cutoff }, ct);
    }


    public Task<int> DeleteExpiredProofsAsync(DateTimeOffset now, int batchSize, CancellationToken ct)
    {
        const string sql = """
            WITH expired AS (
                SELECT TOP (@BatchSize) ReplayKey FROM dbo.DeviceProofReplay
                WHERE ExpiresAtUtc <= @Now ORDER BY ExpiresAtUtc, ReplayKey
            )
            DELETE FROM expired;
            SELECT @@ROWCOUNT;
            """;
        return SingleAsync<int>(sql, new { Now = now, BatchSize = batchSize }, ct);
    }


    private async Task<IReadOnlyList<T>> ListAsync<T>(string sql, object parameters, CancellationToken ct)
    {
        var connection = await _uow.GetOpenConnectionAsync(ct);
        var rows = await connection.QueryAsync<T>(new CommandDefinition(sql, parameters, _uow.Transaction,
            cancellationToken: ct));
        return rows.AsList();
    }


    private async Task<T> SingleAsync<T>(string sql, object parameters, CancellationToken ct)
    {
        var connection = await _uow.GetOpenConnectionAsync(ct);
        return (await connection.QuerySingleOrDefaultAsync<T>(new CommandDefinition(sql, parameters, _uow.Transaction,
            cancellationToken: ct)))!;
    }


    private async Task ExecuteAsync(string sql, object parameters, CancellationToken ct)
    {
        var connection = await _uow.GetOpenConnectionAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(sql, parameters, _uow.Transaction, cancellationToken: ct));
    }
}
