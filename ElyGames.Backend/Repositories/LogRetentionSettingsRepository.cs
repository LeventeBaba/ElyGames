using ElyGames.Backend.Abstractions.Persistence;
using ElyGames.Backend.Abstractions.Repositories;
using ElyGames.Backend.Models;
using Dapper;

namespace ElyGames.Backend.Repositories;

public sealed class LogRetentionSettingsRepository : ILogRetentionSettingsRepository
{
    private readonly IUnitOfWork _uow;


    public LogRetentionSettingsRepository(IUnitOfWork uow)
    {
        _uow = uow;
    }




    public async Task<LogRetentionSettings?> GetAsync(CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT [AutomaticDeletionEnabled], [RetentionSeconds]
            FROM [dbo].[LogRetentionSettings]
            WHERE [SingletonId] = 1;
            """;
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<LogRetentionSettings>(new CommandDefinition(sql,
            transaction: _uow.Transaction, cancellationToken: cancellationToken));
    }


    public async Task UpdateAsync(LogRetentionSettings settings, CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE [dbo].[LogRetentionSettings]
            SET [AutomaticDeletionEnabled] = @AutomaticDeletionEnabled, [RetentionSeconds] = @RetentionSeconds
            WHERE [SingletonId] = 1;
            """;
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var updated = await connection.ExecuteAsync(new CommandDefinition(sql, settings,
            _uow.Transaction, cancellationToken: cancellationToken));
        if (updated != 1)
        {
            throw new InvalidOperationException("The log retention settings row is missing.");
        }
    }
}
