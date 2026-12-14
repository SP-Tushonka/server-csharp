using System.Text.Json.Nodes;
using NUnit.Framework;
using SPTarkov.Server.Core.Loaders;

namespace UnitTests.Tests.Utils;

[TestFixture]
public class ConfigPresetDriftTests
{
    private static JsonObject Parse(string json)
    {
        return JsonNode.Parse(json)!.AsObject();
    }

    [Test]
    public void Find_IsEmptyWhenDefaultsAreUnchanged()
    {
        var disk = Parse("""{"a":1,"b":{"c":[1,2]},"other":5}""");
        var patch = Parse("""{"a":9,"b":{"c":[3]}}""");
        var baseline = Parse("""{"a":1,"b":{"c":[1,2]}}""");

        Assert.That(ConfigPresetDrift.Find("CORE", disk, patch, baseline), Is.Empty);
    }

    [Test]
    public void Find_IgnoresChangesToKeysThePresetDoesNotSet()
    {
        var disk = Parse("""{"a":1,"other":6}""");
        var patch = Parse("""{"a":9}""");
        var baseline = Parse("""{"a":1}""");

        Assert.That(ConfigPresetDrift.Find("CORE", disk, patch, baseline), Is.Empty);
    }

    [Test]
    public void Find_ReportsChangedRemovedAndArrayDefaults()
    {
        var disk = Parse("""{"a":2,"b":{"d":1},"list":[1,2,3]}""");
        var patch = Parse("""{"a":9,"b":{"c":9},"list":[7]}""");
        var baseline = Parse("""{"a":1,"b":{"c":4},"list":[1,2]}""");

        var drift = ConfigPresetDrift.Find("CORE", disk, patch, baseline);

        Assert.That(drift.Select(entry => entry.Path), Is.EquivalentTo(new[] { "/a", "/b/c", "/list" }));
        Assert.That(drift.Single(entry => entry.Path == "/a").Current!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(drift.Single(entry => entry.Path == "/b/c").Current, Is.Null);
        Assert.That(drift.All(entry => entry.ConfigId == "CORE"), Is.True);
    }

    [Test]
    public void Find_ReportsKeysSptAddedWhereThePresetAddedOne()
    {
        var disk = Parse("""{"map":{"new":5}}""");
        var patch = Parse("""{"map":{"new":1}}""");
        var baseline = Parse("""{"map":{"new":null}}""");

        var drift = ConfigPresetDrift.Find("CORE", disk, patch, baseline).Single();

        Assert.That(drift.Path, Is.EqualTo("/map/new"));
        Assert.That(drift.Baseline, Is.Null);
    }
}
