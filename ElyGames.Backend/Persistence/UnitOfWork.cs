using ElyGames.Backend.Abstractions.Persistence;
using System.Data;
using System.Data.Common;

namespace ElyGames.Backend.Persistence;

public sealed class UnitOfWork : IUnitOfWork
{
    private readonly DbConnection _connection;
    private readonly ILogger<UnitOfWork> _logger;
    private DbTransaction? _transaction;
    private bool _transactionCleanupFailed;
    private bool _disposed;


    public UnitOfWork(DbConnection connection, ILogger<UnitOfWork> logger)
    {
        _connection = connection;
        _logger = logger;
    }




    public DbTransaction? Transaction => _transaction;


    public async Task<DbConnection> GetOpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (_transactionCleanupFailed)
        {
            throw new InvalidOperationException("The database connection cannot be reused after a transaction cleanup failure.");
        }

        if (_connection.State != ConnectionState.Open)
        {
            if (_transaction is not null)
            {
                throw new InvalidOperationException("The database connection closed during a transaction.");
            }

            await _connection.OpenAsync(cancellationToken);
        }

        return _connection;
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
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_transaction is not null)
        {
            throw new InvalidOperationException("A database transaction is already active.");
        }

        var connection = await GetOpenConnectionAsync(cancellationToken);
        var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        _transaction = transaction;

        var rollingBack = false;
        try
        {
            var result = await operation(cancellationToken);
            if (shouldCommit?.Invoke(result) == false)
            {
                rollingBack = true;
                await transaction.RollbackAsync(CancellationToken.None);
            }
            else
            {
                cancellationToken.ThrowIfCancellationRequested();
                await transaction.CommitAsync(cancellationToken);
            }

            return result;
        }
        catch
        {
            if (rollingBack)
            {
                _transactionCleanupFailed = true;
            }
            else
            {
                await TryRollbackAsync(transaction);
            }

            throw;
        }
        finally
        {
            try
            {
                await transaction.DisposeAsync();
            }
            catch (Exception exception)
            {
                _transactionCleanupFailed = true;
                _logger.LogError("Could not dispose the database transaction ({ErrorType}).", exception.GetType().Name);
            }
            finally
            {
                _transaction = null;
            }
        }
    }


    private async Task TryRollbackAsync(DbTransaction transaction)
    {
        try
        {
            if (transaction.Connection is not null)
            {
                // A canceled request must still be able to roll back.
                await transaction.RollbackAsync(CancellationToken.None);
            }
        }
        catch (Exception exception)
        {
            _transactionCleanupFailed = true;
            _logger.LogError("Could not roll back the database transaction ({ErrorType}).", exception.GetType().Name);
        }
    }


    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            if (_transaction is not null)
            {
                // SQL Server rolls back any pending transaction when it is disposed.
                await _transaction.DisposeAsync();
            }
        }
        finally
        {
            _transaction = null;
            await _connection.DisposeAsync();
        }
    }
}
