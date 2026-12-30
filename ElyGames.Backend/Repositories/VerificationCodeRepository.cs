using ElyGames.Backend.Abstractions.Persistence;
using ElyGames.Backend.Abstractions.Repositories;
using ElyGames.Backend.Internals.VerificationCodes;
using ElyGames.Backend.Models;
using Dapper;

namespace ElyGames.Backend.Repositories;

public sealed class VerificationCodeRepository : IVerificationCodeRepository
{
    private readonly IUnitOfWork _uow;


    public VerificationCodeRepository(IUnitOfWork uow)
    {
        _uow = uow;
    }




    public async Task<VerificationCode?> FindActiveAsync(
        Guid userId, VerificationCodeType type, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT TOP (1) [Id], [Code], [ExpiresAt], [Type], [UserId]
            FROM [dbo].[VerificationCode]
            WHERE [UserId] = @UserId
                AND [Type] = @Type
                AND [ExpiresAt] > TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00')
            ORDER BY [ExpiresAt] DESC, [Id];
            """;

        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var parameters = new { UserId = userId, Type = (byte)type };
        return await connection.QuerySingleOrDefaultAsync<VerificationCode>(new CommandDefinition(sql, parameters,
            _uow.Transaction, cancellationToken: cancellationToken));
    }


    public async Task<VerificationCode?> FindActiveByDigestAsync(
        VerificationCodeType type, string digest, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT TOP (2) [Id], [Code], [ExpiresAt], [Type], [UserId]
            FROM [dbo].[VerificationCode]
            WHERE [Code] = @Digest AND [Type] = @Type
                AND [ExpiresAt] > TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00');
            """;
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var parameters = new { Type = (byte)type, Digest = digest };
        var codes = (await connection.QueryAsync<VerificationCode>(new CommandDefinition(sql, parameters,
            _uow.Transaction, cancellationToken: cancellationToken))).AsList();
        return codes.Count == 1 ? codes[0] : null;
    }


    public async Task InsertAsync(VerificationCode verificationCode, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(verificationCode.Type))
        {
            throw new InvalidOperationException("The verification code has an unsupported purpose.");
        }

        const string sql = """
            INSERT INTO [dbo].[VerificationCode] ([Id], [Code], [ExpiresAt], [Type], [UserId])
            VALUES (@Id, @Code, @ExpiresAt, @Type, @UserId);
            """;

        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(sql, verificationCode, _uow.Transaction,
            cancellationToken: cancellationToken));
    }


    public async Task<bool> TryConsumeAsync(
        Guid codeId, Guid userId, VerificationCodeType type, CancellationToken cancellationToken)
    {
        const string sql = """
            DELETE FROM [dbo].[VerificationCode]
            WHERE [Id] = @Id
                AND [UserId] = @UserId
                AND [Type] = @Type
                AND [ExpiresAt] > TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00');
            """;

        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var parameters = new { Id = codeId, UserId = userId, Type = (byte)type };
        var affectedRows = await connection.ExecuteAsync(new CommandDefinition(sql, parameters,
            _uow.Transaction, cancellationToken: cancellationToken));
        return affectedRows == 1;
    }


    public async Task<int> DeleteExpiredAsync(CancellationToken cancellationToken)
    {
        const string sql = """
            DELETE FROM [dbo].[VerificationCode]
            WHERE [ExpiresAt] <= TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00');
            """;

        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        return await connection.ExecuteAsync(new CommandDefinition(sql, transaction: _uow.Transaction,
            cancellationToken: cancellationToken));
    }
}
