using ElyGames.Backend.Internals;

namespace ElyGames.Backend.Responses.EmailTemplates;

public sealed class EmailTemplateDetailResponse
{
    public required Guid Id { get; init; }
    public required string Name { get; init; }
    public required string Subject { get; init; }
    public required string Body { get; init; }
    public required string Type { get; init; }
    public required string Language { get; init; }
    public required bool IsActive { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public required DateTimeOffset LastModifiedAt { get; init; }
}
