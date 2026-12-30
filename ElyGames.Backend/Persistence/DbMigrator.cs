using ElyGames.Backend.Abstractions.Persistence;
using ElyGames.Backend.Constants;
using Dapper;

namespace ElyGames.Backend.Persistence;

public sealed class DbMigrator : IDbMigrator
{
    private readonly IUnitOfWork _uow;


    public DbMigrator(IUnitOfWork uow)
    {
        _uow = uow;
    }




    public async Task MigrateAsync(int schemaVersion, CancellationToken cancellationToken)
    {
        var transaction = _uow.Transaction
            ?? throw new InvalidOperationException("Schema migration requires the startup transaction.");

        for (var version = schemaVersion; version < DbConstants.CurrentSchemaVersion; version++)
        {
            var targetVersion = version + 1;
            var scriptFileName = FormattableString.Invariant($"{targetVersion:D2}_UpgradeToSchemaV{targetVersion}.sql");
            var resourceName = $"ElyGames.Backend.Persistence.DbTableMigrationScripts.{scriptFileName}";
            await using var resource = typeof(DbMigrator).Assembly.GetManifestResourceStream(resourceName)
                ?? throw new InvalidOperationException(
                    $"Missing embedded migration from database schema {version} to {targetVersion} ('{scriptFileName}').");
            using var reader = new StreamReader(resource);
            var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
            var sql = await reader.ReadToEndAsync(cancellationToken);
            await connection.ExecuteAsync(new CommandDefinition(sql, transaction: transaction,
                cancellationToken: cancellationToken));
        }
    }
}
