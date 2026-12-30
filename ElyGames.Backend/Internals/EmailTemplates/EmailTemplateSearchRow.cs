namespace ElyGames.Backend.Internals.EmailTemplates;

public sealed class EmailTemplateSearchRow
{
    public required Guid Id { get; init; }
    public required string Name { get; init; }
    public required string Subject { get; init; }
    public required EmailTemplateType Type { get; init; }
    public required Language Language { get; init; }
    public required bool IsActive { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public required DateTimeOffset LastModifiedAt { get; init; }
    public required long TotalResults { get; init; }
}
