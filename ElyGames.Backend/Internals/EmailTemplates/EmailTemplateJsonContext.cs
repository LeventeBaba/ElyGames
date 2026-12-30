using System.Text.Json.Serialization;

namespace ElyGames.Backend.Internals.EmailTemplates;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(EmailTemplateSeedEntry[]))]
internal sealed partial class EmailTemplateJsonContext : JsonSerializerContext
{
}
