using System.Text.Json;
using NUnit.Framework;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Utils;

namespace UnitTests.Tests.Utils;

[TestFixture]
public class LocationUnionTests
{
    private const string ItemStart = "{\"_id\":\"6789ed773bca0026060e8100\",\"_tpl\":\"664fce7a90294949fe2d81cb\"";

    private JsonSerializerOptions _options = default!;

    [SetUp]
    public void Setup()
    {
        DI.GetInstance().GetService<JsonUtil>();
        _options = JsonUtil.JsonSerializerOptionsNoIndent!;
    }

    [Test]
    public void ItemLocation_Grid_ReadsAndWritesRotationAsNumber()
    {
        var item = Read(ItemStart + ""","location":{"x":1,"y":2,"r":"Vertical","isSearched":true}}""");

        Assert.That(item.Location is ItemLocation location && location.X == 1 && location.R == ItemRotation.Vertical, Is.True);
        Assert.That(Write(item), Does.Contain("""
            "location":{"x":1,"y":2,"isSearched":true,"r":1}
            """));
    }

    [Test]
    public void ItemLocation_CartridgeIndex_RoundTrips()
    {
        var item = Read(ItemStart + ""","location":3}""");

        Assert.That(item.Location is int index && index == 3, Is.True);
        Assert.That(Write(item), Does.Contain("\"location\":3"));
    }

    [Test]
    public void ItemLocation_Missing_StaysMissing()
    {
        var item = Read(ItemStart + "}");

        Assert.That(item.Location, Is.Null);
        Assert.That(Write(item), Does.Not.Contain("location"));
    }

    [TestCase("""{"Prefab":"Usec_6"}""")]
    [TestCase("""{"Prefab":{"path":"assets/content/characters/character/prefabs/top_security_husky.bundle","rcid":""}}""")]
    public void Prefab_BothShapes_RoundTrip(string json)
    {
        var properties = JsonSerializer.Deserialize<CustomizationProperties>(json, _options)!;

        Assert.That(JsonSerializer.Serialize(properties, _options), Does.Contain(json.Trim('{', '}')));
    }

    private Item Read(string json)
    {
        return JsonSerializer.Deserialize<Item>(json, _options)!;
    }

    private string Write(Item item)
    {
        return JsonSerializer.Serialize(item, _options);
    }
}
