using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.EmailTemplates;

namespace ElyGames.Backend.Models;

public sealed class EmailTemplate
{
    public required Guid Id { get; set; }
    public required string Name { get; set; }
    public required string Subject { get; set; }
    public required string Body { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public required DateTimeOffset LastModifiedAt { get; set; }
    public required bool IsActive { get; set; }
    public required EmailTemplateType Type { get; set; }
    public required Language Language { get; set; }
}