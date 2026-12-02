using System.Text.Json;
using NUnit.Framework;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;

namespace UnitTests.Tests.Utils;

[TestFixture]
public class StringOrIntTests
{
    private JsonSerializerOptions _options = default!;

    [SetUp]
    public void Setup()
    {
        DI.GetInstance().GetService<JsonUtil>();
        _options = JsonUtil.JsonSerializerOptionsNoIndent!;
    }

    [TestCase("""{"traderId":"5ac3b934156ae10c4430e83c"}""")]
    [TestCase("""{"traderId":4}""")]
    [TestCase("""{}""")]
    public void Reward_TraderId_RoundTrips(string json)
    {
        var reward = JsonSerializer.Deserialize<Reward>(json, _options)!;

        Assert.That(JsonSerializer.Serialize(reward, _options), Does.Contain(json.Trim('{', '}')));
    }

    [Test]
    public void List_MixedValues_ReadAsTheirCase()
    {
        var values = JsonSerializer.Deserialize<List<StringOrInt>>("""["Started",4,null]""", _options)!;

        Assert.That(values[0].String, Is.EqualTo("Started"));
        Assert.That(values[0].IsInt, Is.False);
        Assert.That(values[1].Int, Is.EqualTo(4));
        Assert.That(values[1].IsString, Is.False);
        Assert.That(values[2].Value, Is.Null);
        Assert.That(JsonSerializer.Serialize(values, _options), Is.EqualTo("""["Started",4,null]"""));
    }

    [Test]
    public void Equality_ComparesValues()
    {
        StringOrInt? text = "5";
        StringOrInt? number = 5;

        Assert.That(text == (StringOrInt)"5", Is.True);
        Assert.That(number == (StringOrInt)5, Is.True);
        Assert.That(text == number, Is.False);
        Assert.That(number.ToString(), Is.EqualTo("5"));
    }
}
