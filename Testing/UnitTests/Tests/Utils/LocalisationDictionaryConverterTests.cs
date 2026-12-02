using System.Text.Json;
using System.Text.Json.Serialization;
using NUnit.Framework;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json.Converters;

namespace UnitTests.Tests.Utils;

[TestFixture]
public class LocalisationDictionaryConverterTests
{
    private const string Json = """{"en":{"a b":"Hello","c":"Bye é"},"fr":{"a b":"Hello","c":"Au revoir"},"ru":[]}""";

    private JsonSerializerOptions _options = default!;

    [SetUp]
    public void Setup()
    {
        DI.GetInstance().GetService<JsonUtil>();
        _options = new JsonSerializerOptions(JsonUtil.JsonSerializerOptionsNoIndent!);
        _options.Converters.Add(new LocalisationDictionaryConverter<string>());
        _options.Converters.Add(new LocalisationDictionaryConverter<MongoId>());
    }

    [Test]
    public void Read_RepeatedKeysAndValues_ShareOneInstance()
    {
        var result = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(Json, _options)!;

        var englishKey = result["en"].Keys.First(key => key == "a b");
        var frenchKey = result["fr"].Keys.First(key => key == "a b");
        Assert.That(frenchKey, Is.SameAs(englishKey));
        Assert.That(result["fr"]["a b"], Is.SameAs(result["en"]["a b"]));
    }

    [Test]
    public void Read_EscapedTextAndEmptyArray_MatchesDefaultReader()
    {
        var result = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(Json, _options)!;

        Assert.That(result["en"]["c"], Is.EqualTo("Bye é"));
        Assert.That(result["ru"], Is.Empty);
    }

    [Test]
    public void Write_SameOutputAsDefaultWriter()
    {
        var value = new Dictionary<string, Dictionary<string, string>>
        {
            ["en"] = new() { ["a"] = "Hello \"quoted\" é", ["b"] = null! },
            ["fr"] = new() { ["a"] = "Bonjour" },
        };

        var expected = JsonSerializer.Serialize(value, JsonUtil.JsonSerializerOptionsNoIndent);

        Assert.That(JsonSerializer.Serialize(value, _options), Is.EqualTo(expected));
    }

    [Test]
    public void ReadWrite_MongoIdKeys_RoundTrip()
    {
        var id = new MongoId();
        var json = "{\"en\":{\"" + id + "\":\"Hello\"},\"fr\":{\"" + id + "\":\"Hello\"}}";

        var result = JsonSerializer.Deserialize<Dictionary<string, Dictionary<MongoId, string>>>(json, _options)!;

        Assert.That(result["fr"][id], Is.SameAs(result["en"][id]));
        Assert.That(JsonSerializer.Serialize(result, _options), Is.EqualTo(json));
    }

    [Test]
    public async Task ReadFromStream_EmptyArrays_ReadAsEmpty()
    {
        // A small buffer makes the reader see partial JSON, as it does while a database file streams in
        var options = new JsonSerializerOptions(_options) { DefaultBufferSize = 16 };
        using var stream = new MemoryStream("""{"empty":[],"nested":{"en":[],"fr":{"a":"b"}},"after":1}"""u8.ToArray());

        var result = await JsonSerializer.DeserializeAsync<StreamHolder>(stream, options);

        Assert.That(result!.Empty, Is.Empty);
        Assert.That(result.Nested["en"], Is.Empty);
        Assert.That(result.Nested["fr"]["a"], Is.EqualTo("b"));
        Assert.That(result.After, Is.EqualTo(1));
    }

    public sealed class StreamHolder
    {
        [JsonPropertyName("empty")]
        [JsonConverter(typeof(LocalisationDictionaryConverter<MongoId>))]
        public Dictionary<string, Dictionary<MongoId, string>> Empty { get; set; } = null!;

        [JsonPropertyName("nested")]
        [JsonConverter(typeof(LocalisationDictionaryConverter<string>))]
        public Dictionary<string, Dictionary<string, string>> Nested { get; set; } = null!;

        [JsonPropertyName("after")]
        public int After { get; set; }
    }
}
