using System.Data;
using System.Data.Common;

namespace ElyGames.Backend.Abstractions.Persistence;

/// <summary>
/// Owns one database connection per scope and supports one active transaction.
/// Await each operation before starting another operation in the same scope.
/// </summary>
public interface IUnitOfWork : IAsyncDisposable
{
    /// <summary>
    /// Pass this value to Dapper's CommandDefinition along with the command's cancellation token.
    /// The unit of work owns the transaction.
    /// </summary>
    DbTransaction? Transaction { get; }

    /// <summary>
    /// Returns the connection owned by this scope. Callers must leave it open and undisposed.
    /// </summary>
    Task<DbConnection> GetOpenConnectionAsync(CancellationToken cancellationToken = default);

    Task BeginTransactionAsync(
        IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
        CancellationToken cancellationToken = default);

    Task CommitAsync(CancellationToken cancellationToken = default);

    Task RollbackAsync(CancellationToken cancellationToken = default);
}
