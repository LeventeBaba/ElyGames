using ElyGames.Backend.Abstractions.Persistence;
using ElyGames.Backend.Constants;
using Dapper;
using Microsoft.Data.SqlClient;

namespace ElyGames.Backend.Persistence;

public sealed class DbSchemaInstaller : IDbSchemaInstaller
{
    private const string ResourcePrefix = "ElyGames.Backend.Persistence.DbTableCreationScripts.";
    private const string InitializationLockResource = "ElyGames.Backend.SchemaInitialization";

    private readonly IUnitOfWork _uow;


    public DbSchemaInstaller(IUnitOfWork uow)
    {
        _uow = uow;
    }




    public async Task AcquireInitializationLockAsync(CancellationToken cancellationToken)
    {
        const string sql = """
            DECLARE @Result int;
            EXEC @Result = sys.sp_getapplock
                @Resource = @ResourceName,
                @LockMode = N'Exclusive',
                @LockOwner = N'Transaction',
                @LockTimeout = @TimeoutMilliseconds;
            SELECT @Result;
            """;

        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var parameters = new { ResourceName = InitializationLockResource, TimeoutMilliseconds = 15_000 };
        var result = await connection.ExecuteScalarAsync<int>(new CommandDefinition(sql, parameters,
            _uow.Transaction, cancellationToken: cancellationToken));

        if (result < 0)
        {
            throw new InvalidOperationException($"Could not acquire the database initialization lock (result {result}).");
        }
    }


    public async Task<DbSchemaTable[]> GetRequiredTablesAsync(int schemaVersion, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT [required].[TableName], [required].[ScriptFileName],
                CAST(CASE WHEN [existing].[object_id] IS NOT NULL THEN 1 ELSE 0 END AS bit) AS [Exists],
                CAST(CASE WHEN [existing].[type] = 'U' THEN 1 ELSE 0 END AS bit) AS [IsTable]
            FROM (VALUES
                (@DbMetaDataTableName, N'01_CreateDbMetaDataTable.sql', 1),
                (N'dbo.EmailTemplate', N'02_CreateEmailTemplateTable.sql', 1),
                (N'dbo.[User]', N'03_CreateUserTable.sql', 1),
                (N'dbo.VerificationCode', N'04_CreateVerificationCodeTable.sql', 1),
                (N'dbo.EmailRetryQueueItem', N'05_CreateEmailRetryQueueItemTable.sql', 1),
                (N'dbo.LogRetentionSettings', N'06_CreateLogRetentionSettingsTable.sql', 1),
                (N'dbo.Device', N'07_CreateDeviceTable.sql', 1),
                (N'dbo.DeviceSession', N'08_CreateDeviceSessionTable.sql', 1),
                (N'dbo.DeviceSessionRefreshToken', N'09_CreateDeviceSessionRefreshTokenTable.sql', 1),
                (N'dbo.DeviceProofReplay', N'10_CreateDeviceProofReplayTable.sql', 1),
                (N'dbo.UserSecurityAction', N'11_CreateUserSecurityActionTable.sql', 1)
            ) AS [required] ([TableName], [ScriptFileName], [IntroducedInVersion])
            LEFT JOIN sys.objects AS [existing]
                ON [existing].[object_id] = OBJECT_ID([required].[TableName])
            WHERE [required].[IntroducedInVersion] <= @SchemaVersion
            ORDER BY [required].[ScriptFileName];
            """;

        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var parameters = new { DbConstants.DbMetaDataTableName, SchemaVersion = schemaVersion };
        var tables = await connection.QueryAsync<DbSchemaTable>(new CommandDefinition(sql, parameters,
            _uow.Transaction, cancellationToken: cancellationToken));

        return tables.ToArray();
    }


    public async Task CreateTablesAsync(IEnumerable<DbSchemaTable> tables, CancellationToken cancellationToken)
    {
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var assembly = typeof(DbSchemaInstaller).Assembly;

        foreach (var table in tables)
        {
            var resourceName = ResourcePrefix + table.ScriptFileName;
            await using var stream = assembly.GetManifestResourceStream(resourceName)
                ?? throw new InvalidOperationException($"Missing embedded schema script '{resourceName}'.");
            using var reader = new StreamReader(stream);
            var sql = await reader.ReadToEndAsync(cancellationToken);

            try
            {
                await connection.ExecuteAsync(new CommandDefinition(sql, transaction: _uow.Transaction,
                    cancellationToken: cancellationToken));
            }
            catch (SqlException exception)
            {
                throw new InvalidOperationException(
                    $"Schema script '{table.ScriptFileName}' failed for {table.TableName} (SQL error {exception.Number}).",
                    exception);
            }
        }
    }
}
