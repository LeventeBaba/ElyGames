using ElyGames.Backend.Persistence;

namespace ElyGames.Backend.Abstractions.Persistence;

public interface IDbSchemaInstaller
{
    Task AcquireInitializationLockAsync(CancellationToken cancellationToken);

    Task<DbSchemaTable[]> GetRequiredTablesAsync(int schemaVersion, CancellationToken cancellationToken);

    Task CreateTablesAsync(IEnumerable<DbSchemaTable> tables, CancellationToken cancellationToken);
}
