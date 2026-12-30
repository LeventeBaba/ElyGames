using System.Text.Json.Serialization;

namespace ElyGames.Backend.Internals.EmailDelivery;

[JsonSerializable(typeof(Email))]
internal sealed partial class EmailRetryPayloadJsonContext : JsonSerializerContext
{
}
