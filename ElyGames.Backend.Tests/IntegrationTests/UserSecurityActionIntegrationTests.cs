using Dapper;
using ElyGames.Backend.Abstractions.Persistence;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Tests.Infrastructure;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.IntegrationTests;

[TestClass]
[TestCategory("Integration")]
public sealed class UserSecurityActionIntegrationTests
{
    private string _connectionString = string.Empty;


    [TestInitialize]
    public async Task InitializeAsync()
    {
        _connectionString = await SqlServerTestFixture.CreateDatabaseAsync();
    }


    [TestCleanup]
    public async Task CleanUpAsync()
    {
        if (_connectionString.Length > 0)
        {
            await SqlServerTestFixture.DropDatabaseAsync(_connectionString);
        }
    }


    [TestMethod]
    public async Task WritesCanExceedTheSoftLimitAndCleanupKeepsTheNewestEligibleActions()
    {
        await using var factory = new ElyGamesApiFactory(_connectionString);
        using var client = factory.CreateApiClient();
        await using var connection = new SqlConnection(_connectionString);
        var userId = await SecurityActionTestData.SeedAccountAsync(
            connection, "busy@example.com", "Busy42", null, UserRole.VerifiedUser, Language.HU);
        var otherId = await SecurityActionTestData.SeedAccountAsync(
            connection, "quiet@example.com", "Quiet42", null, UserRole.UnverifiedUser, Language.HU);

        var limit = UserSecurityActionConstants.SoftLimitPerUser;
        var loginCount = limit + UserSecurityActionConstants.CleanupDeleteBatchSize;
        var oldestLoginAt = DateTimeOffset.UtcNow.AddDays(-1);
        var loginRows = Enumerable.Range(0, loginCount).Select(index => new
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Type = (byte)SecurityActionType.Login,
            OccurredAtUtc = oldestLoginAt.AddSeconds(index)
        }).ToArray();
        await connection.ExecuteAsync("""
            INSERT INTO dbo.UserSecurityAction (Id, UserId, [Type], OccurredAtUtc)
            VALUES (@Id, @UserId, @Type, @OccurredAtUtc);
            """, loginRows);

        var deviceId = Guid.NewGuid();
        await using var scope = factory.Services.CreateAsyncScope();
        var actions = scope.ServiceProvider.GetRequiredService<IUserSecurityActionService>();
        var unit = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        await unit.ExecuteInTransactionAsync(token => actions.RecordAsync(userId, SecurityActionType.DeviceRemoval, token,
            deviceId: deviceId, description: "Removed a device."), CancellationToken.None);

        var before = (await SecurityActionTestData.ReadAsync(connection, userId)).ToArray();
        Assert.HasCount(loginCount + 3, before);
        var protectedIds = before.Where(action => action.Type is SecurityActionType.Registration or SecurityActionType.EmailVerification)
            .Select(action => action.Id).ToArray();
        Assert.HasCount(2, protectedIds);

        var excess = before.Length - limit;
        Assert.AreEqual(excess, await actions.CleanUpAsync(CancellationToken.None));
        Assert.AreEqual(0, await actions.CleanUpAsync(CancellationToken.None));

        var after = (await SecurityActionTestData.ReadAsync(connection, userId)).ToArray();
        Assert.HasCount(limit, after);
        CollectionAssert.AreEqual(loginRows.Skip(excess).Select(row => row.Id).ToArray(),
            after.Where(action => action.Type == SecurityActionType.Login).Select(action => action.Id).ToArray());
        CollectionAssert.IsSubsetOf(protectedIds, after.Select(action => action.Id).ToArray());
        var removal = after.Single(action => action.Type == SecurityActionType.DeviceRemoval);
        Assert.AreEqual(deviceId, removal.DeviceId);
        Assert.AreEqual("Removed a device.", removal.Description);
        Assert.AreEqual(SecurityActionType.Registration, (await SecurityActionTestData.ReadAsync(connection, otherId)).Single().Type);
    }


    [TestMethod]
    public async Task RollsBackTheSecurityActionWhenItsOperationFails()
    {
        await using var factory = new ElyGamesApiFactory(_connectionString);
        using var client = factory.CreateApiClient();
        await using var connection = new SqlConnection(_connectionString);
        var userId = await SecurityActionTestData.SeedAccountAsync(
            connection, "rollback@example.com", "Rollback42", null, UserRole.UnverifiedUser, Language.HU);

        await using var scope = factory.Services.CreateAsyncScope();
        var actions = scope.ServiceProvider.GetRequiredService<IUserSecurityActionService>();
        var unit = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var failure = new InvalidOperationException("Simulated failure after the security action was written.");
        var error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            unit.ExecuteInTransactionAsync(async cancellationToken =>
            {
                await actions.RecordAsync(userId, SecurityActionType.Login, cancellationToken);
                throw failure;
            }, CancellationToken.None));

        Assert.AreSame(failure, error);
        Assert.AreEqual(SecurityActionType.Registration, (await SecurityActionTestData.ReadAsync(connection, userId)).Single().Type);
    }
}
