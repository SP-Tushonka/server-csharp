using System.Text.Json;
using System.Text.Json.Serialization;

namespace SPTarkov.Server.Core.Utils.Json.Converters;

public class StringOrIntConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert)
    {
        return typeToConvert == typeof(StringOrInt);
    }

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        return new StringOrIntConverter();
    }
}

public class StringOrIntConverter : JsonConverter<StringOrInt>
{
    public override StringOrInt Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                return reader.GetString()!;

            case JsonTokenType.Number:
                if (reader.TryGetInt32(out var intValue))
                {
                    return intValue;
                }
                break;

            case JsonTokenType.Null:
                return default;

            default:
                throw new Exception($"Unable to translate object type {reader.TokenType} to StringOrInt.");
        }

        return default;
    }

    public override void Write(Utf8JsonWriter writer, StringOrInt value, JsonSerializerOptions options)
    {
        switch (value.Value)
        {
            case string text:
                writer.WriteStringValue(text);
                break;

            case int number:
                writer.WriteNumberValue(number);
                break;

            default:
                writer.WriteNullValue();
                break;
        }
    }
}
