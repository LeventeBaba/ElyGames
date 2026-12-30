namespace ElyGames.Backend.Abstractions.Persistence;

public interface IDbMigrator
{
    Task MigrateAsync(int schemaVersion, CancellationToken cancellationToken);
}
