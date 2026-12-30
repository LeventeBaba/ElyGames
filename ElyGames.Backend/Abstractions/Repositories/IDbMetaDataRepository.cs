using ElyGames.Backend.Models;

namespace ElyGames.Backend.Abstractions.Repositories;

public interface IDbMetaDataRepository
{
    Task<DbMetaData?> GetAsync(CancellationToken cancellationToken = default);

    Task InsertAsync(DbMetaData metadata, CancellationToken cancellationToken = default);

    Task UpdateSchemaVersionAsync(int previousVersion, int schemaVersion, CancellationToken cancellationToken);
}
