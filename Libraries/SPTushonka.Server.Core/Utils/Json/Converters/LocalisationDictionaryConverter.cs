using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SPTarkov.Server.Core.Utils.Json.Converters;

/// <summary>
///     Reads a table of text per language, keeping one copy of each key and value repeated across its languages.
///     Untranslated languages repeat the English text and every language repeats the same keys.
///     An empty array reads as an empty table.
/// </summary>
public sealed class LocalisationDictionaryConverter<TKey> : JsonConverter<Dictionary<string, Dictionary<TKey, string>>>
    where TKey : notnull
{
    public override Dictionary<string, Dictionary<TKey, string>> Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options
    )
    {
        var result = new Dictionary<string, Dictionary<TKey, string>>();
        if (reader.TokenType == JsonTokenType.StartArray)
        {
            SkipArray(ref reader);
            return result;
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException($"Expected an object for {typeToConvert.Name}, got {reader.TokenType}");
        }

        var keyConverter = GetKeyConverter(options);
        var pool = new StringPool();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var language = pool.Get(ref reader);
            reader.Read();
            result[language] = ReadTexts(ref reader, keyConverter, pool, options);
        }

        return result;
    }

    public override void Write(Utf8JsonWriter writer, Dictionary<string, Dictionary<TKey, string>> value, JsonSerializerOptions options)
    {
        var keyConverter = GetKeyConverter(options);
        writer.WriteStartObject();
        foreach (var (language, texts) in value)
        {
            writer.WritePropertyName(language);
            if (texts is null)
            {
                writer.WriteNullValue();
                continue;
            }

            writer.WriteStartObject();
            foreach (var (key, text) in texts)
            {
                if (keyConverter is null)
                {
                    writer.WritePropertyName((string)(object)key);
                }
                else
                {
                    keyConverter.WriteAsPropertyName(writer, key, options);
                }

                writer.WriteStringValue(text);
            }

            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }

    private static Dictionary<TKey, string> ReadTexts(
        ref Utf8JsonReader reader,
        JsonConverter<TKey>? keyConverter,
        StringPool pool,
        JsonSerializerOptions options
    )
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                return null!;
            case JsonTokenType.StartArray:
                SkipArray(ref reader);
                return [];
            case not JsonTokenType.StartObject:
                throw new JsonException($"Expected an object of texts, got {reader.TokenType}");
        }

        var texts = new Dictionary<TKey, string>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var key = keyConverter is null
                ? (TKey)(object)pool.Get(ref reader)
                : keyConverter.ReadAsPropertyName(ref reader, typeof(TKey), options);
            reader.Read();
            texts[key] = reader.TokenType == JsonTokenType.Null ? null! : pool.Get(ref reader);
        }

        return texts;
    }

    // Skip throws while the file is still streaming in. The whole value is buffered by now, so TrySkip succeeds
    private static void SkipArray(ref Utf8JsonReader reader)
    {
        if (!reader.TrySkip())
        {
            throw new JsonException("Could not skip an array of texts");
        }
    }

    private static JsonConverter<TKey>? GetKeyConverter(JsonSerializerOptions options)
    {
        return typeof(TKey) == typeof(string) ? null : (JsonConverter<TKey>)options.GetConverter(typeof(TKey));
    }

    private sealed class StringPool
    {
        private const int StackLimit = 256;
        private readonly Dictionary<string, string> _strings = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string>.AlternateLookup<ReadOnlySpan<char>> _lookup;

        public StringPool()
        {
            _lookup = _strings.GetAlternateLookup<ReadOnlySpan<char>>();
        }

        public string Get(ref Utf8JsonReader reader)
        {
            if (reader.TokenType is not (JsonTokenType.String or JsonTokenType.PropertyName))
            {
                throw new JsonException($"Expected a string, got {reader.TokenType}");
            }

            if (reader.ValueIsEscaped || reader.HasValueSequence)
            {
                var text = reader.GetString()!;
                if (_strings.TryGetValue(text, out var pooled))
                {
                    return pooled;
                }

                _strings[text] = text;
                return text;
            }

            var utf8 = reader.ValueSpan;
            char[]? rented = null;
            var buffer = utf8.Length <= StackLimit ? stackalloc char[StackLimit] : (rented = ArrayPool<char>.Shared.Rent(utf8.Length));
            var chars = buffer[..Encoding.UTF8.GetChars(utf8, buffer)];

            if (!_lookup.TryGetValue(chars, out var existing))
            {
                existing = new string(chars);
                _strings[existing] = existing;
            }

            if (rented is not null)
            {
                ArrayPool<char>.Shared.Return(rented);
            }

            return existing;
        }
    }
}
