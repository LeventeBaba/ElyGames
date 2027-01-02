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


    public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken)
    {
        return ExecuteInTransactionAsync(async token =>
        {
            await operation(token);
            return true;
        }, cancellationToken);
    }


    public async Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken,
        Func<TResult, bool>? shouldCommit = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        TransactionsStarted++;
        try
        {
            var result = await operation(cancellationToken);
            if (shouldCommit?.Invoke(result) == false)
            {
                Rollbacks++;
            }
            else
            {
                cancellationToken.ThrowIfCancellationRequested();
                Commits++;
            }

            return result;
        }
        catch
        {
            Rollbacks++;
            throw;
        }
    }


    public ValueTask DisposeAsync()
    {
        return ValueTask.CompletedTask;
    }
}
