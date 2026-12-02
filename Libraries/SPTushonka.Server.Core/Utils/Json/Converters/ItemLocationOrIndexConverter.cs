using System.Text.Json;
using System.Text.Json.Serialization;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace SPTarkov.Server.Core.Utils.Json.Converters;

public class ItemLocationOrIndexConverter : JsonConverter<ItemLocationOrIndex>
{
    public override ItemLocationOrIndex Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.Number => reader.GetInt32(),
            JsonTokenType.StartObject => JsonSerializer.Deserialize<ItemLocation>(ref reader, options)!,
            JsonTokenType.Null => default,
            _ => throw new JsonException($"Unable to read {reader.TokenType} as an item location"),
        };
    }

    public override void Write(Utf8JsonWriter writer, ItemLocationOrIndex value, JsonSerializerOptions options)
    {
        switch (value.Value)
        {
            case ItemLocation location:
                JsonSerializer.Serialize(writer, location, options);
                break;

            case int index:
                writer.WriteNumberValue(index);
                break;

            default:
                writer.WriteNullValue();
                break;
        }
    }
}
