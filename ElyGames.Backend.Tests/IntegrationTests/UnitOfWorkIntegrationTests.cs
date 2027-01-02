using Dapper;
using ElyGames.Backend.Persistence;
using ElyGames.Backend.Tests.Infrastructure;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.IntegrationTests;

[TestClass]
[TestCategory("Integration")]
public sealed class UnitOfWorkIntegrationTests
{
    private string _connectionString = string.Empty;


    [TestInitialize]
    public async Task InitializeAsync()
    {
        _connectionString = await SqlServerTestFixture.CreateDatabaseAsync();
        await using var connection = new SqlConnection(_connectionString);
        await connection.ExecuteAsync("CREATE TABLE dbo.TransactionProbe (Id int NOT NULL PRIMARY KEY);");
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
    public async Task CommitsWriteEvenWhenOperationReturnsFalse()
    {
        await using var unit = CreateUnitOfWork();

        var accepted = await unit.ExecuteInTransactionAsync(async token =>
        {
            await InsertAsync(unit, 1, token);
            return false;
        }, CancellationToken.None);

        Assert.IsFalse(accepted);
        Assert.IsNull(unit.Transaction);
        CollectionAssert.AreEqual(new[] { 1 }, await ReadIdsAsync());
    }


    [TestMethod]
    public async Task RollsBackWriteWhenCommitPredicateRejectsResult()
    {
        await using var unit = CreateUnitOfWork();

        var result = await unit.ExecuteInTransactionAsync(async token =>
        {
            await InsertAsync(unit, 1, token);
            return 1;
        }, CancellationToken.None, shouldCommit: affectedCount => affectedCount > 1);

        Assert.AreEqual(1, result);
        Assert.IsNull(unit.Transaction);
        Assert.IsEmpty(await ReadIdsAsync());
    }


    [TestMethod]
    public async Task RollsBackAfterAnExceptionAndKeepsTheScopeUsable()
    {
        await using var unit = CreateUnitOfWork();
        var originalError = new InvalidOperationException("The operation failed after a write.");

        var error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            unit.ExecuteInTransactionAsync(async token =>
            {
                await InsertAsync(unit, 1, token);
                throw originalError;
            }, CancellationToken.None));

        Assert.AreSame(originalError, error);
        Assert.IsNull(unit.Transaction);
        await unit.ExecuteInTransactionAsync(token => InsertAsync(unit, 2, token), CancellationToken.None);
        CollectionAssert.AreEqual(new[] { 2 }, await ReadIdsAsync());
    }


    [TestMethod]
    public async Task RollsBackWhenTheRequestIsCanceledBeforeCommit()
    {
        await using var unit = CreateUnitOfWork();
        using var cancellation = new CancellationTokenSource();

        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() =>
            unit.ExecuteInTransactionAsync(async token =>
            {
                await InsertAsync(unit, 1, token);
                cancellation.Cancel();
            }, cancellation.Token));

        Assert.IsNull(unit.Transaction);
        Assert.IsEmpty(await ReadIdsAsync());
    }


    [TestMethod]
    public async Task RejectsNestedTransactionAndKeepsOuterTransactionActive()
    {
        await using var unit = CreateUnitOfWork();

        await unit.ExecuteInTransactionAsync(async token =>
        {
            var outerTransaction = unit.Transaction;
            await InsertAsync(unit, 1, token);

            var error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
                unit.ExecuteInTransactionAsync(innerToken => InsertAsync(unit, 2, innerToken), token));

            StringAssert.Contains(error.Message, "already active");
            Assert.AreSame(outerTransaction, unit.Transaction);
            await InsertAsync(unit, 3, token);
        }, CancellationToken.None);

        Assert.IsNull(unit.Transaction);
        CollectionAssert.AreEqual(new[] { 1, 3 }, await ReadIdsAsync());
    }


    private UnitOfWork CreateUnitOfWork()
    {
        return new UnitOfWork(new SqlConnection(_connectionString), NullLogger<UnitOfWork>.Instance);
    }


    private static async Task InsertAsync(UnitOfWork unit, int id, CancellationToken cancellationToken)
    {
        var connection = await unit.GetOpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition("INSERT INTO dbo.TransactionProbe (Id) VALUES (@Id);",
            new { Id = id }, unit.Transaction, cancellationToken: cancellationToken));
    }


    private async Task<int[]> ReadIdsAsync()
    {
        await using var connection = new SqlConnection(_connectionString);
        var ids = await connection.QueryAsync<int>("SELECT Id FROM dbo.TransactionProbe ORDER BY Id;");
        return ids.ToArray();
    }
}
