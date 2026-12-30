using ElyGames.Backend.Abstractions.Persistence;
using System.Data;
using System.Data.Common;

namespace ElyGames.Backend.Persistence;

public sealed class UnitOfWork : IUnitOfWork
{
    private readonly DbConnection _connection;
    private DbTransaction? _transaction;
    private bool _disposed;


    public UnitOfWork(DbConnection connection)
    {
        _connection = connection;
    }




    public DbTransaction? Transaction => _transaction;


    public async Task<DbConnection> GetOpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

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


    public async Task BeginTransactionAsync(
        IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_transaction is not null)
        {
            throw new InvalidOperationException("A database transaction is already active.");
        }

        var openConnection = await GetOpenConnectionAsync(cancellationToken);
        _transaction = await openConnection.BeginTransactionAsync(isolationLevel, cancellationToken);
    }


    public async Task CommitAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var transaction = _transaction ?? throw new InvalidOperationException("No database transaction is active.");

        await transaction.CommitAsync(cancellationToken);
        _transaction = null;
        await transaction.DisposeAsync();
    }


    public async Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var transaction = _transaction ?? throw new InvalidOperationException("No database transaction is active.");

        await transaction.RollbackAsync(cancellationToken);
        _transaction = null;
        await transaction.DisposeAsync();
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
