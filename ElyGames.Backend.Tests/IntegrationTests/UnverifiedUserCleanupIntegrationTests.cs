using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.VerificationCodes;
using ElyGames.Backend.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.IntegrationTests;

[TestClass]
[TestCategory("Integration")]
public sealed class UnverifiedUserCleanupIntegrationTests
{
    private static string _connectionString = string.Empty;
    private static ElyGamesApiFactory? _factory;


    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        _connectionString = await SqlServerTestFixture.CreateDatabaseAsync();
        _factory = new ElyGamesApiFactory(_connectionString);
        using var client = _factory.CreateApiClient();
    }


    [ClassCleanup]
    public static async Task StopAsync()
    {
        try
        {
            if (_factory is not null)
            {
                await _factory.DisposeAsync();
            }
        }
        finally
        {
            if (_connectionString.Length > 0)
            {
                await SqlServerTestFixture.DropDatabaseAsync(_connectionString);
            }
        }
    }


    [TestMethod]
    public async Task CleanupDeletesOnlyOldUnverifiedUsersWithoutActiveCodesAndRemovesDependents()
    {
        await using var connection = new SqlConnection(_connectionString);
        var old = DateTimeOffset.UtcNow.AddDays(-8);
        var expiredId = await InsertUserAsync(connection, old, UserRole.UnverifiedUser);
        var activeId = await InsertUserAsync(connection, old, UserRole.UnverifiedUser);
        var recentId = await InsertUserAsync(connection, DateTimeOffset.UtcNow.AddDays(-6), UserRole.UnverifiedUser);
        var verifiedId = await InsertUserAsync(connection, old, UserRole.VerifiedUser);
        var bannedId = await InsertUserAsync(connection, old, UserRole.BannedUser);
        await InsertCodeAsync(connection, expiredId, DateTimeOffset.UtcNow.AddMinutes(-1), VerificationCodeType.EmailConfirmation);
        await InsertCodeAsync(connection, activeId, DateTimeOffset.UtcNow.AddMinutes(15), VerificationCodeType.PasswordReset);
        await connection.ExecuteAsync("""
            INSERT INTO [dbo].[EmailRetryQueueItem]
                ([Id], [UserId], [ProtectedMessage], [CreatedAt], [LastTriedSendingAt], [NextAttemptAt], [RetryCount])
            VALUES (NEWID(), @UserId, 0x01, SYSUTCDATETIME(), SYSUTCDATETIME(), DATEADD(minute, 5, SYSUTCDATETIME()), 0);
            """, new { UserId = expiredId });

        Assert.AreEqual(1, await CleanUpAsync());

        var remaining = (await connection.QueryAsync<Guid>("SELECT [Id] FROM [dbo].[User] WHERE [Id] IN @Ids;",
            new { Ids = new[] { expiredId, activeId, recentId, verifiedId, bannedId } })).ToArray();
        CollectionAssert.AreEquivalent(new[] { activeId, recentId, verifiedId, bannedId }, remaining);
        Assert.AreEqual(0, await connection.QuerySingleAsync<int>("""
            SELECT (SELECT COUNT(*) FROM [dbo].[VerificationCode] WHERE [UserId] = @UserId) +
                   (SELECT COUNT(*) FROM [dbo].[EmailRetryQueueItem] WHERE [UserId] = @UserId) +
                   (SELECT COUNT(*) FROM dbo.UserSecurityAction WHERE UserId = @UserId);
            """, new { UserId = expiredId }));
    }


    [TestMethod]
    public async Task CleanupRechecksTheCodeAfterWaitingForTheUserLock()
    {
        await using var writer = new SqlConnection(_connectionString);
        var userId = await InsertUserAsync(writer, DateTimeOffset.UtcNow.AddDays(-8), UserRole.UnverifiedUser);
        await writer.OpenAsync();
        await using var transaction = await writer.BeginTransactionAsync();
        await writer.ExecuteScalarAsync<Guid>(
            "SELECT [Id] FROM [dbo].[User] WITH (UPDLOCK, INDEX([PK_User])) WHERE [Id] = @UserId;",
            new { UserId = userId }, transaction);
        var writerSession = await writer.ExecuteScalarAsync<int>("SELECT @@SPID;", transaction: transaction);

        var cleanup = CleanUpAsync();
        try
        {
            await using var watcher = new SqlConnection(_connectionString);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!await watcher.ExecuteScalarAsync<bool>(new CommandDefinition("""
                SELECT CAST(CASE WHEN EXISTS (
                    SELECT 1 FROM sys.dm_exec_requests WHERE blocking_session_id = @WriterSession
                ) THEN 1 ELSE 0 END AS bit);
                """, new { WriterSession = writerSession }, cancellationToken: timeout.Token)))
            {
                Assert.IsFalse(cleanup.IsCompleted, "Cleanup should still be waiting on the user lock.");
                await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token);
            }

            await writer.ExecuteAsync("""
                INSERT INTO [dbo].[VerificationCode] ([Id], [UserId], [Type], [Code], [ExpiresAt])
                VALUES (NEWID(), @UserId, @Type, N'1-test-digest', DATEADD(hour, 1, SYSUTCDATETIME()));
                """, new { UserId = userId, Type = (byte)VerificationCodeType.EmailConfirmation }, transaction);
            await transaction.CommitAsync();
        }
        catch
        {
            if (transaction.Connection is not null)
            {
                await transaction.RollbackAsync();
            }

            await cleanup;
            throw;
        }

        Assert.AreEqual(0, await cleanup);
        Assert.AreEqual(1, await writer.QuerySingleAsync<int>(
            "SELECT COUNT(*) FROM [dbo].[User] WHERE [Id] = @UserId;", new { UserId = userId }));
    }


    private static async Task<int> CleanUpAsync()
    {
        await using var scope = _factory!.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IUserService>().DeleteExpiredUnverifiedUsersAsync(CancellationToken.None);
    }


    private static async Task<Guid> InsertUserAsync(SqlConnection connection, DateTimeOffset registeredAt, UserRole role)
    {
        var userId = Guid.NewGuid();
        await connection.ExecuteAsync("""
            INSERT INTO [dbo].[User] ([Id], [Email], [Username], [PasswordHash], [PasswordSalt], [Role], [Language])
            VALUES (@Id, @Email, @Username, 0x01, 0x02, @Role, 0);
            """, new
        {
            Id = userId,
            Email = $"cleanup-{userId:N}@example.com",
            Username = userId.ToString("N"),
            Role = (byte)role
        });
        await SecurityActionTestData.SeedRegistrationAsync(connection, userId, registeredAt, isVerified: role == UserRole.VerifiedUser);
        return userId;
    }


    private static Task InsertCodeAsync(SqlConnection connection, Guid userId, DateTimeOffset expiresAt, VerificationCodeType type)
    {
        return connection.ExecuteAsync("""
            INSERT INTO [dbo].[VerificationCode] ([Id], [UserId], [Type], [Code], [ExpiresAt])
            VALUES (NEWID(), @UserId, @Type, N'1-test-digest', @ExpiresAt);
            """, new { UserId = userId, Type = (byte)type, ExpiresAt = expiresAt });
    }
}
