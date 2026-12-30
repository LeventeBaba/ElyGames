using ElyGames.Backend.Abstractions.Persistence;
using ElyGames.Backend.Abstractions.Repositories;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace ElyGames.Backend.Repositories;

public sealed class DbMetaDataRepository : IDbMetaDataRepository
{
    private readonly IUnitOfWork _uow;


    public DbMetaDataRepository(IUnitOfWork uow)
    {
        _uow = uow;
    }




    public async Task<DbMetaData?> GetAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT TOP (2)
                [SingletonId], [SchemaVersion], [CreatedAt], [LastUpdatedSchemaAt],
                [LastUpdatedSchemaBy], [PreviousSchemaVersion], [SchemaUpdateNotes]
            FROM [dbo].[DbMetaData];
            """;

        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var command = new CommandDefinition(sql, transaction: _uow.Transaction, cancellationToken: cancellationToken);
        (byte SingletonId, DbMetaData Metadata)[] rows;

        try
        {
            rows = (await connection.QueryAsync<byte, DbMetaData, (byte SingletonId, DbMetaData Metadata)>(
                command,
                (singletonId, metadata) => (singletonId, metadata),
                splitOn: nameof(DbMetaData.SchemaVersion))).ToArray();
        }
        catch (SqlException exception) when (exception.Number == 207)
        {
            throw new InvalidOperationException("The dbo.DbMetaData table has an incompatible layout.", exception);
        }

        return rows.Length switch
        {
            0 => null,
            1 when rows[0].SingletonId == DbConstants.DbMetaDataSingletonId => rows[0].Metadata,
            1 => throw new InvalidOperationException("The dbo.DbMetaData row must have SingletonId = 1."),
            _ => throw new InvalidOperationException("The dbo.DbMetaData table contains more than one row.")
        };
    }


    public async Task InsertAsync(DbMetaData metadata, CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO [dbo].[DbMetaData]
            (
                [SingletonId], [SchemaVersion], [CreatedAt], [LastUpdatedSchemaAt],
                [LastUpdatedSchemaBy], [PreviousSchemaVersion], [SchemaUpdateNotes]
            )
            VALUES
            (
                @SingletonId, @SchemaVersion, @CreatedAt, @LastUpdatedSchemaAt,
                @LastUpdatedSchemaBy, @PreviousSchemaVersion, @SchemaUpdateNotes
            );
            """;

        var parameters = new
        {
            SingletonId = DbConstants.DbMetaDataSingletonId,
            metadata.SchemaVersion,
            metadata.CreatedAt,
            metadata.LastUpdatedSchemaAt,
            metadata.LastUpdatedSchemaBy,
            metadata.PreviousSchemaVersion,
            metadata.SchemaUpdateNotes
        };

        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(sql, parameters, _uow.Transaction,
            cancellationToken: cancellationToken));
    }


    public async Task UpdateSchemaVersionAsync(
        int previousVersion, int schemaVersion, CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE [dbo].[DbMetaData]
            SET [SchemaVersion] = @SchemaVersion,
                [PreviousSchemaVersion] = @PreviousVersion,
                [LastUpdatedSchemaAt] = TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00'),
                [LastUpdatedSchemaBy] = N'ElyGames.Backend',
                [SchemaUpdateNotes] = @Notes
            WHERE [SingletonId] = @SingletonId AND [SchemaVersion] = @PreviousVersion;
            """;
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var parameters = new
        {
            SchemaVersion = schemaVersion,
            PreviousVersion = previousVersion,
            SingletonId = DbConstants.DbMetaDataSingletonId,
            Notes = $"Upgraded schema {previousVersion} to {schemaVersion}."
        };
        var affected = await connection.ExecuteAsync(new CommandDefinition(sql, parameters, _uow.Transaction,
            cancellationToken: cancellationToken));
        if (affected != 1)
        {
            throw new InvalidOperationException("The database schema version changed during migration.");
        }
    }
}
