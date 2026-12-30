using System.Text.Json.Serialization;

namespace ElyGames.Backend.Internals.EmailTemplates;

internal sealed class EmailTemplateSeedEntry
{
    [JsonConverter(typeof(JsonStringEnumConverter<EmailTemplateType>))]
    public required EmailTemplateType Type { get; init; }

    [JsonConverter(typeof(JsonStringEnumConverter<Language>))]
    public required Language Language { get; init; }

    public required string Name { get; init; }
    public required string Subject { get; init; }
    public required string BodyFile { get; init; }
}
