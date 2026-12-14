using System.Text.Json.Nodes;
using NUnit.Framework;
using SPTarkov.Server.Core.Utils.Json;

namespace UnitTests.Tests.Utils;

[TestFixture]
public class JsonMergePatchTests
{
    private static JsonObject Parse(string json)
    {
        return JsonNode.Parse(json)!.AsObject();
    }

    [Test]
    public void Apply_MergesObjectsReplacesValuesAndRemovesNulls()
    {
        var target = Parse("""{"a":1,"b":{"c":2,"d":3},"e":[1,2],"f":"x"}""");
        var patch = Parse("""{"a":5,"b":{"c":null,"g":4},"e":[3],"f":null,"h":{"i":null,"j":1}}""");

        var result = JsonMergePatch.Apply(target, patch);

        Assert.That(
            JsonNode.DeepEquals(result, Parse("""{"a":5,"b":{"d":3,"g":4},"e":[3],"h":{"j":1}}""")),
            Is.True,
            result!.ToJsonString()
        );
    }

    [Test]
    public void Apply_DoesNotModifyPatch()
    {
        var patch = Parse("""{"a":{"b":1}}""");

        var first = JsonMergePatch.Apply(Parse("{}"), patch)!.AsObject();
        first["a"]!["b"] = 2;

        Assert.That(patch["a"]!["b"]!.GetValue<int>(), Is.EqualTo(1));
    }

    [Test]
    public void Create_RoundTripsThroughApply()
    {
        var source = Parse("""{"a":1,"b":{"c":2,"d":3},"e":[1,2],"f":"x"}""");
        var target = Parse("""{"a":1,"b":{"c":2,"d":4},"e":[1,2,3],"g":true}""");

        var patch = JsonMergePatch.Create(source, target);
        var result = JsonMergePatch.Apply(source.DeepClone(), patch);

        Assert.That(JsonNode.DeepEquals(patch, Parse("""{"b":{"d":4},"e":[1,2,3],"g":true,"f":null}""")), Is.True, patch.ToJsonString());
        Assert.That(JsonNode.DeepEquals(result, target), Is.True, result!.ToJsonString());
    }

    [Test]
    public void Create_IsEmptyForEqualDocuments()
    {
        var document = Parse("""{"a":{"b":[1,{"c":2}]}}""");

        Assert.That(JsonMergePatch.Create(document, document.DeepClone().AsObject()).Count, Is.EqualTo(0));
    }

    [Test]
    public void Create_WithoutRemovals_IgnoresKeysMissingFromTarget()
    {
        var source = Parse("""{"a":1,"b":{"c":2,"newer":3},"newer":4}""");
        var partialTarget = Parse("""{"a":2,"b":{"c":2}}""");

        var patch = JsonMergePatch.Create(source, partialTarget, includeRemovals: false);

        Assert.That(JsonNode.DeepEquals(patch, Parse("""{"a":2}""")), Is.True, patch.ToJsonString());
    }

    [Test]
    public void Combine_MatchesApplyingBothPatchesInOrder()
    {
        var target = Parse("""{"a":1,"b":{"c":2,"d":3},"e":4}""");
        var first = Parse("""{"a":5,"b":{"c":null},"e":null}""");
        var second = Parse("""{"a":6,"b":{"x":1},"e":7}""");

        var sequential = JsonMergePatch.Apply(JsonMergePatch.Apply(target.DeepClone(), first), second);
        var combined = JsonMergePatch.Apply(target.DeepClone(), JsonMergePatch.Combine(first, second));

        Assert.That(JsonNode.DeepEquals(combined, sequential), Is.True, combined!.ToJsonString());
        Assert.That(first["a"]!.GetValue<int>(), Is.EqualTo(5));
    }

    [Test]
    public void Select_ReadsSourceValuesAtPatchedPaths()
    {
        var source = Parse("""{"a":1,"b":{"c":2,"d":3},"e":5}""");
        var patch = Parse("""{"a":9,"b":{"c":9,"x":9},"y":{"z":9}}""");

        var selection = JsonMergePatch.Select(source, patch);

        Assert.That(JsonNode.DeepEquals(selection, Parse("""{"a":1,"b":{"c":2,"x":null},"y":null}""")), Is.True, selection.ToJsonString());
    }

    [Test]
    public void Select_RestoresValuesAfterPatchIsRemoved()
    {
        var clean = Parse("""{"a":1,"b":{"c":2},"d":{"e":1}}""");
        var patch = Parse("""{"a":5,"b":{"added":1},"d":{"e":null}}""");
        var runtime = JsonMergePatch.Apply(clean.DeepClone(), patch);

        var restored = JsonMergePatch.Apply(runtime, JsonMergePatch.Select(clean, patch));

        Assert.That(JsonNode.DeepEquals(restored, clean), Is.True, restored!.ToJsonString());
    }
}
