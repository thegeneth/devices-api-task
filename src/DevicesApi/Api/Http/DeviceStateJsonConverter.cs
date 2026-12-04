using System.Text.Json;
using System.Text.Json.Serialization;
using DevicesApi.Domain;

namespace DevicesApi.Api.Http;

/// <summary>
/// JSON representation of <see cref="DeviceState"/>: exactly the canonical names used in query strings
/// and the database. Unlike <see cref="JsonStringEnumConverter"/> it does not also accept member names
/// ("InUse") or numbers, so there is a single accepted spelling everywhere.
/// </summary>
internal sealed class DeviceStateJsonConverter : JsonConverter<DeviceState>
{
    public override DeviceState Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String && DeviceStateNames.TryParse(reader.GetString(), out var state))
        {
            return state;
        }

        throw new JsonException($"Device state must be one of: {string.Join(", ", DeviceStateNames.All)}.");
    }

    public override void Write(Utf8JsonWriter writer, DeviceState value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToName());
    }
}
