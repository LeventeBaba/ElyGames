using System.Data;
using System.Data.Common;
using ElyGames.Backend.Abstractions.Persistence;

namespace ElyGames.Backend.Tests.Fakes;

internal sealed class FakeUnitOfWork : IUnitOfWork
{
    public DbTransaction? Transaction => null;

    public int TransactionsStarted { get; private set; }

    public int Commits { get; private set; }

    public int Rollbacks { get; private set; }


    public Task<DbConnection> GetOpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        throw new NotSupportedException();
    }


    public Task BeginTransactionAsync(IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
        CancellationToken cancellationToken = default)
    {
        TransactionsStarted++;
        return Task.CompletedTask;
    }


    public Task CommitAsync(CancellationToken cancellationToken = default)
    {
        Commits++;
        return Task.CompletedTask;
    }


    public Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        Rollbacks++;
        return Task.CompletedTask;
    }


    public ValueTask DisposeAsync()
    {
        return ValueTask.CompletedTask;
    }
}
