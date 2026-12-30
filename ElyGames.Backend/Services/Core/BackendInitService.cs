using ElyGames.Backend.Abstractions.Persistence;
using ElyGames.Backend.Abstractions.Repositories;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Models;
using ElyGames.Backend.Persistence;
using Microsoft.Data.SqlClient;

namespace ElyGames.Backend.Services.Core;

public sealed class BackendInitService : IBackendInitService
{
    private readonly IUnitOfWork _uow;
    private readonly IDbMetaDataRepository _metadataRepository;
    private readonly IDbSchemaInstaller _schemaInstaller;
    private readonly IDbMigrator _dbMigrator;
    private readonly IEmailTemplateService _emailTemplateService;
    private readonly ILogger<BackendInitService> _logger;


    public BackendInitService(
        IUnitOfWork uow,
        IDbMetaDataRepository metadataRepository,
        IDbSchemaInstaller schemaInstaller,
        IDbMigrator dbMigrator,
        IEmailTemplateService emailTemplateService,
        ILogger<BackendInitService> logger)
    {
        _uow = uow;
        _metadataRepository = metadataRepository;
        _schemaInstaller = schemaInstaller;
        _dbMigrator = dbMigrator;
        _emailTemplateService = emailTemplateService;
        _logger = logger;
    }




    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        bool initialized;
        int? migratedFromVersion = null;
        int? detectedVersion = null;
        var stage = "OpenTransaction";

        try
        {
            // Beginning the transaction opens the scoped connection before any schema checks.
            await _uow.BeginTransactionAsync(cancellationToken: cancellationToken);
            stage = "AcquireInitializationLock";
            await _schemaInstaller.AcquireInitializationLockAsync(cancellationToken);

            stage = "ValidateSchema";
            var tables = await _schemaInstaller.GetRequiredTablesAsync(DbConstants.CurrentSchemaVersion, cancellationToken);
            var metadataTable = tables.Single(table => table.TableName == DbConstants.DbMetaDataTableName);
            initialized = !metadataTable.IsTable;

            if (initialized)
            {
                var conflicts = tables.Where(table => table.Exists).Select(table => table.TableName).ToArray();

                if (conflicts.Length > 0)
                {
                    throw new InvalidOperationException(
                        $"The dbo.DbMetaData table is missing, but these schema objects already exist ({string.Join(", ", conflicts)}).");
                }

                stage = "InstallSchema";
                await _schemaInstaller.CreateTablesAsync(tables, cancellationToken);

                var now = DateTimeOffset.UtcNow;
                await _metadataRepository.InsertAsync(new DbMetaData
                {
                    SchemaVersion = DbConstants.CurrentSchemaVersion,
                    CreatedAt = now,
                    LastUpdatedSchemaAt = now,
                    LastUpdatedSchemaBy = "ElyGames.Backend"
                }, cancellationToken);
            }
            else
            {
                var metadata = await _metadataRepository.GetAsync(cancellationToken)
                    ?? throw new InvalidOperationException("The dbo.DbMetaData table exists but has no metadata row.");
                detectedVersion = metadata.SchemaVersion;

                if (metadata.SchemaVersion < DbConstants.MinimumSupportedSchemaVersion
                    || metadata.SchemaVersion > DbConstants.CurrentSchemaVersion)
                {
                    throw new InvalidOperationException(
                        $"Database schema version {metadata.SchemaVersion} is outside the supported range " +
                        $"{DbConstants.MinimumSupportedSchemaVersion}–{DbConstants.CurrentSchemaVersion}.");
                }

                if (metadata.SchemaVersion < DbConstants.CurrentSchemaVersion)
                {
                    migratedFromVersion = metadata.SchemaVersion;
                    var previousTables = await _schemaInstaller.GetRequiredTablesAsync(
                        metadata.SchemaVersion, cancellationToken);
                    RequireTables(previousTables);

                    stage = "MigrateSchema";
                    await _dbMigrator.MigrateAsync(metadata.SchemaVersion, cancellationToken);
                    tables = await _schemaInstaller.GetRequiredTablesAsync(DbConstants.CurrentSchemaVersion, cancellationToken);
                    RequireTables(tables);
                    await _metadataRepository.UpdateSchemaVersionAsync(
                        metadata.SchemaVersion, DbConstants.CurrentSchemaVersion, cancellationToken);
                }
                else
                {
                    RequireTables(tables);
                }
            }

            stage = "SeedEmailTemplates";
            await _emailTemplateService.SeedDefaultsAsync(cancellationToken);
            stage = "CommitInitialization";
            await _uow.CommitAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            if (_uow.Transaction?.Connection is not null)
            {
                try
                {
                    // An expired startup token must not cancel the rollback.
                    await _uow.RollbackAsync();
                }
                catch (Exception rollbackError)
                {
                    _logger.LogError(rollbackError, "Could not roll back database initialization.");
                }
            }

            var sqlError = exception as SqlException ?? exception.GetBaseException() as SqlException;
            _logger.LogError(LoggingConstants.DatabaseInitializationFailureEventId,
                "Database startup failed at {StartupStage}. Error {ErrorType}, SQL error {SqlErrorNumber}, "
                + "detected schema {DetectedSchemaVersion}, supported range {MinimumSchemaVersion}–{CurrentSchemaVersion}.",
                stage, exception.GetType().Name, sqlError?.Number, detectedVersion,
                DbConstants.MinimumSupportedSchemaVersion, DbConstants.CurrentSchemaVersion);
            throw;
        }

        if (initialized)
        {
            _logger.LogInformation("Initialized the database at schema version {SchemaVersion}.",
                DbConstants.CurrentSchemaVersion);
        }
        else if (migratedFromVersion is { } previousVersion)
        {
            _logger.LogInformation("Migrated database schema {PreviousVersion} to {SchemaVersion}.",
                previousVersion, DbConstants.CurrentSchemaVersion);
        }
        else
        {
            _logger.LogDebug("Verified database schema version {SchemaVersion}.", DbConstants.CurrentSchemaVersion);
        }
    }


    private void RequireTables(IEnumerable<DbSchemaTable> tables)
    {
        var missingTables = tables.Where(table => !table.IsTable).Select(table => table.TableName).ToArray();
        if (missingTables.Length > 0)
        {
            throw new InvalidOperationException(
                $"The database metadata exists, but required tables are missing ({string.Join(", ", missingTables)}).");
        }
    }
}
