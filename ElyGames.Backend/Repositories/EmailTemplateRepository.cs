using ElyGames.Backend.Abstractions.Persistence;
using ElyGames.Backend.Abstractions.Repositories;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.EmailTemplates;
using ElyGames.Backend.Models;
using ElyGames.Backend.Persistence;
using Dapper;

namespace ElyGames.Backend.Repositories;

public sealed class EmailTemplateRepository : IEmailTemplateRepository
{
    private const string SearchCollation = "Latin1_General_100_CI_AS_SC";
    private readonly IUnitOfWork _uow;


    public EmailTemplateRepository(IUnitOfWork uow)
    {
        _uow = uow;
    }




    public async Task<IReadOnlyList<EmailTemplate>> FindActiveAsync(
        EmailTemplateType type, Language language, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT TOP (2) [Id], [Name], [Subject], [Body], [CreatedAt], [LastModifiedAt], [IsActive], [Type], [Language]
            FROM [dbo].[EmailTemplate]
            WHERE [Type] = @Type AND [Language] = @Language AND [IsActive] = 1;
            """;
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var parameters = new { Type = (byte)type, Language = (byte)language };
        var rows = await connection.QueryAsync<EmailTemplate>(new CommandDefinition(sql, parameters,
            _uow.Transaction, cancellationToken: cancellationToken));
        return rows.AsList();
    }


    public async Task<IReadOnlyList<EmailTemplate>> GetAllAsync(CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT [Id], [Name], [Subject], [Body], [CreatedAt], [LastModifiedAt], [IsActive], [Type], [Language]
            FROM [dbo].[EmailTemplate];
            """;
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<EmailTemplate>(new CommandDefinition(sql, transaction: _uow.Transaction,
            cancellationToken: cancellationToken));
        return rows.AsList();
    }


    public async Task<(IReadOnlyList<EmailTemplateSearchRow> Rows, long TotalResults)> SearchAsync(
        EmailTemplateSearchCriteria criteria, CancellationToken cancellationToken)
    {
        var orderBy = criteria.OrderedBy switch
        {
            EmailTemplateOrderByOptions.LastModifiedAtDescending => "[LastModifiedAt] DESC",
            EmailTemplateOrderByOptions.LastModifiedAtAscending => "[LastModifiedAt] ASC",
            EmailTemplateOrderByOptions.CreatedAtDescending => "[CreatedAt] DESC",
            EmailTemplateOrderByOptions.CreatedAtAscending => "[CreatedAt] ASC",
            EmailTemplateOrderByOptions.NameAscending => $"[Name] COLLATE {SearchCollation} ASC",
            EmailTemplateOrderByOptions.NameDescending => $"[Name] COLLATE {SearchCollation} DESC",
            EmailTemplateOrderByOptions.SubjectAscending => $"[Subject] COLLATE {SearchCollation} ASC",
            EmailTemplateOrderByOptions.SubjectDescending => $"[Subject] COLLATE {SearchCollation} DESC",
            _ => throw new ArgumentOutOfRangeException(nameof(criteria), "Unsupported email template sort.")
        };

        var predicates = new List<string>();
        if (criteria.IsActive.HasValue)
        {
            predicates.Add("[IsActive] = @IsActive");
        }

        var pattern = criteria.SearchExpression is null
            ? null
            : SqlLikeSearchPattern.CreateContainsPattern(criteria.SearchExpression);
        if (pattern is not null)
        {
            var searchPredicates = criteria.SearchFields.Select(field =>
                $"{GetSearchColumn(field)} COLLATE {SearchCollation} LIKE @Pattern ESCAPE '{SqlLikeSearchPattern.EscapeCharacter}'");
            predicates.Add($"({string.Join(" OR ", searchPredicates)})");
        }

        var whereClause = predicates.Count == 0 ? string.Empty : $"WHERE {string.Join(" AND ", predicates)}";
        // Row 1 carries the count even when the requested page is empty.
        var sql = $"""
            WITH [RankedTemplates] AS
            (
                SELECT [Id], [Name], [Subject], [Type], [Language], [IsActive], [CreatedAt], [LastModifiedAt],
                    ROW_NUMBER() OVER (ORDER BY {orderBy}, [Id] ASC) AS [RowNumber],
                    COUNT_BIG(*) OVER () AS [TotalResults]
                FROM [dbo].[EmailTemplate]
                {whereClause}
            )
            SELECT [Id], [Name], [Subject], [Type], [Language], [IsActive], [CreatedAt], [LastModifiedAt], [TotalResults]
            FROM [RankedTemplates]
            WHERE [RowNumber] = 1 OR ([RowNumber] > @Offset AND [RowNumber] <= @Offset + @PageLength)
            ORDER BY [RowNumber];
            """;

        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var parameters = new { criteria.IsActive, criteria.Offset, criteria.PageLength, Pattern = pattern };
        var rows = (await connection.QueryAsync<EmailTemplateSearchRow>(
            new CommandDefinition(sql, parameters, _uow.Transaction, cancellationToken: cancellationToken))).AsList();
        var totalResults = rows.FirstOrDefault()?.TotalResults ?? 0;
        if (criteria.Offset > 0 && rows.Count > 0)
        {
            rows.RemoveAt(0);
        }

        return (rows, totalResults);
    }


    public async Task InsertAsync(EmailTemplate template, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(template.Type) || !Enum.IsDefined(template.Language))
        {
            throw new InvalidOperationException("The email template has an unsupported type or language.");
        }

        const string sql = """
            INSERT INTO [dbo].[EmailTemplate]
                ([Id], [Name], [Subject], [Body], [CreatedAt], [LastModifiedAt], [IsActive], [Type], [Language])
            VALUES (@Id, @Name, @Subject, @Body, @CreatedAt, @LastModifiedAt, @IsActive, @Type, @Language);
            """;
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(sql, template, _uow.Transaction,
            cancellationToken: cancellationToken));
    }


    public Task<EmailTemplate?> FindByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        return FindByIdAsync(id, lockForUpdate: false, cancellationToken);
    }


    public Task<EmailTemplate?> FindByIdForUpdateAsync(Guid id, CancellationToken cancellationToken)
    {
        return FindByIdAsync(id, lockForUpdate: true, cancellationToken);
    }


    public async Task<(EmailTemplateType Type, Language Language)?> FindPairByIdAsync(Guid id,
        CancellationToken cancellationToken)
    {
        const string sql = "SELECT [Type], [Language] FROM [dbo].[EmailTemplate] WHERE [Id] = @Id;";
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var rows = (await connection.QueryAsync<(byte Type, byte Language)>(
            new CommandDefinition(sql, new { Id = id }, _uow.Transaction, cancellationToken: cancellationToken))).AsList();
        return rows.Count == 0 ? null : ((EmailTemplateType)rows[0].Type, (Language)rows[0].Language);
    }


    public async Task AcquireActivationLockAsync(EmailTemplateType type, Language language,
        CancellationToken cancellationToken)
    {
        const string sql = """
            DECLARE @Result int;
            EXEC @Result = sys.sp_getapplock
                @Resource = @ResourceName,
                @LockMode = N'Exclusive',
                @LockOwner = N'Transaction',
                @LockTimeout = 5000;
            SELECT @Result;
            """;

        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var parameters = new { ResourceName = FormattableString.Invariant($"ElyGames.EmailTemplate.{(byte)type}.{(byte)language}") };
        var result = await connection.ExecuteScalarAsync<int>(new CommandDefinition(sql, parameters,
            _uow.Transaction, cancellationToken: cancellationToken));
        if (result < 0)
        {
            throw new InvalidOperationException($"Could not acquire the email template activation lock (result {result}).");
        }
    }


    public Task<bool> HasTemplatesAsync(EmailTemplateType type, Language language, CancellationToken cancellationToken)
    {
        return HasMatchingTemplateAsync(type, language, activeOnly: false, excludedId: null, cancellationToken);
    }


    public Task<bool> HasActiveAsync(EmailTemplateType type, Language language, CancellationToken cancellationToken)
    {
        return HasMatchingTemplateAsync(type, language, activeOnly: true, excludedId: null, cancellationToken);
    }


    public Task<bool> HasOtherActiveAsync(EmailTemplate template, CancellationToken cancellationToken)
    {
        return HasMatchingTemplateAsync(template.Type, template.Language, activeOnly: true, template.Id, cancellationToken);
    }


    public async Task<IReadOnlyList<EmailTemplate>> FindVersionsForUpdateAsync(
        EmailTemplateType type, Language language, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT [Id], [Name], [Subject], [Body], [CreatedAt], [LastModifiedAt], [IsActive], [Type], [Language]
            FROM [dbo].[EmailTemplate] WITH (UPDLOCK, INDEX([IX_EmailTemplate_Type_Language]))
            WHERE [Type] = @Type AND [Language] = @Language
            ORDER BY [IsActive] DESC, [CreatedAt], [Id];
            """;
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<EmailTemplate>(new CommandDefinition(sql,
            new { Type = (byte)type, Language = (byte)language }, _uow.Transaction, cancellationToken: cancellationToken));
        return rows.AsList();
    }


    public async Task SetActiveAsync(EmailTemplate template, DateTimeOffset modifiedAt, CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE [dbo].[EmailTemplate]
            SET [IsActive] = 0, [LastModifiedAt] = @ModifiedAt
            WHERE [Type] = @Type AND [Language] = @Language AND [IsActive] = 1 AND [Id] <> @Id;

            UPDATE [dbo].[EmailTemplate]
            SET [IsActive] = 1, [LastModifiedAt] = @ModifiedAt
            WHERE [Id] = @Id AND [IsActive] = 0;
            """;
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var parameters = new
        {
            template.Id,
            Type = (byte)template.Type,
            Language = (byte)template.Language,
            ModifiedAt = modifiedAt
        };
        await connection.ExecuteAsync(new CommandDefinition(sql, parameters, _uow.Transaction,
            cancellationToken: cancellationToken));
    }


    public async Task UpdateContentAsync(Guid id, string? name, string? subject, string? body,
        DateTimeOffset modifiedAt, CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE [dbo].[EmailTemplate]
            SET [Name] = COALESCE(@Name, [Name]),
                [Subject] = COALESCE(@Subject, [Subject]),
                [Body] = COALESCE(@Body, [Body]),
                [LastModifiedAt] = @ModifiedAt
            WHERE [Id] = @Id;
            """;
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var parameters = new { Id = id, Name = name, Subject = subject, Body = body, ModifiedAt = modifiedAt };
        await connection.ExecuteAsync(new CommandDefinition(sql, parameters, _uow.Transaction,
            cancellationToken: cancellationToken));
    }


    public async Task<bool?> FindActiveStateForUpdateAsync(Guid id, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT [IsActive] FROM [dbo].[EmailTemplate] WITH (UPDLOCK, INDEX([PK_EmailTemplate]))
            WHERE [Id] = @Id;
            """;
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<bool?>(new CommandDefinition(sql, new { Id = id },
            _uow.Transaction, cancellationToken: cancellationToken));
    }


    public async Task<bool> DeleteInactiveAsync(Guid id, CancellationToken cancellationToken)
    {
        const string sql = "DELETE FROM [dbo].[EmailTemplate] WHERE [Id] = @Id AND [IsActive] = 0;";
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        return await connection.ExecuteAsync(new CommandDefinition(sql, new { Id = id }, _uow.Transaction,
            cancellationToken: cancellationToken)) == 1;
    }


    private async Task<EmailTemplate?> FindByIdAsync(Guid id, bool lockForUpdate, CancellationToken cancellationToken)
    {
        var lockHint = lockForUpdate ? "WITH (UPDLOCK, INDEX([PK_EmailTemplate]))" : string.Empty;
        var sql = $"""
            SELECT [Id], [Name], [Subject], [Body], [CreatedAt], [LastModifiedAt], [IsActive], [Type], [Language]
            FROM [dbo].[EmailTemplate] {lockHint} WHERE [Id] = @Id;
            """;
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<EmailTemplate>(new CommandDefinition(sql, new { Id = id },
            _uow.Transaction, cancellationToken: cancellationToken));
    }


    private async Task<bool> HasMatchingTemplateAsync(EmailTemplateType type, Language language, bool activeOnly,
        Guid? excludedId, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT CAST(CASE WHEN EXISTS
            (
                SELECT 1 FROM [dbo].[EmailTemplate]
                WHERE [Type] = @Type AND [Language] = @Language
                    AND (@ActiveOnly = 0 OR [IsActive] = 1)
                    AND (@ExcludedId IS NULL OR [Id] <> @ExcludedId)
            ) THEN 1 ELSE 0 END AS bit);
            """;
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var parameters = new { Type = (byte)type, Language = (byte)language, ActiveOnly = activeOnly, ExcludedId = excludedId };
        return await connection.ExecuteScalarAsync<bool>(new CommandDefinition(sql, parameters,
            _uow.Transaction, cancellationToken: cancellationToken));
    }


    private string GetSearchColumn(EmailSearchFieldOptions field)
    {
        return field switch
        {
            EmailSearchFieldOptions.Name => "[Name]",
            EmailSearchFieldOptions.Subject => "[Subject]",
            EmailSearchFieldOptions.Body => "[Body]",
            _ => throw new ArgumentOutOfRangeException(nameof(field), field, "Unsupported email template search field.")
        };
    }
}
