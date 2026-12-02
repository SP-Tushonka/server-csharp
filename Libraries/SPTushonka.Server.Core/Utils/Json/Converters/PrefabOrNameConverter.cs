using System.Text.Json;
using System.Text.Json.Serialization;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace SPTarkov.Server.Core.Utils.Json.Converters;

public class PrefabOrNameConverter : JsonConverter<PrefabOrName>
{
    public override PrefabOrName Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.String => reader.GetString()!,
            JsonTokenType.StartObject => JsonSerializer.Deserialize<Prefab>(ref reader, options)!,
            JsonTokenType.Null => default,
            _ => throw new JsonException($"Unable to read {reader.TokenType} as a prefab"),
        };
    }

    public override void Write(Utf8JsonWriter writer, PrefabOrName value, JsonSerializerOptions options)
    {
        switch (value.Value)
        {
            case Prefab prefab:
                JsonSerializer.Serialize(writer, prefab, options);
                break;

            case string name:
                writer.WriteStringValue(name);
                break;

            default:
                writer.WriteNullValue();
                break;
        }
    }
}
