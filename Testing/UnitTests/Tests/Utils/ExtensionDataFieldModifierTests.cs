using System.Reflection;
using System.Text.Json;
using NUnit.Framework;
using SPTarkov.Common.Extensions;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Utils;

namespace UnitTests.Tests.Utils;

[TestFixture]
public class ExtensionDataFieldModifierTests
{
    private static readonly FieldInfo _field = typeof(Item).GetField("_extensionData", BindingFlags.Instance | BindingFlags.NonPublic)!;

    [SetUp]
    public void Setup()
    {
        Assume.That(_field, Is.Not.Null);
        DI.GetInstance().GetService<JsonUtil>();
    }

    [Test]
    public void Serialize_UntouchedModel_CreatesNoDictionary()
    {
        var item = new Item { Id = new MongoId(), Template = ItemTpl.AMMO_127X33_COPPER };

        var json = JsonSerializer.Serialize(item, JsonUtil.JsonSerializerOptionsNoIndent);

        Assert.That(_field.GetValue(item), Is.Null);
        Assert.That(json, Does.Not.Contain("ExtensionData"));
    }

    [Test]
    public void Deserialize_UnknownProperty_IsKeptAndWrittenBack()
    {
        var id = new MongoId();
        var json = "{\"_id\":\"" + id + "\",\"_tpl\":\"" + ItemTpl.AMMO_127X33_COPPER + "\",\"unknownField\":5}";

        var item = JsonSerializer.Deserialize<Item>(json, JsonUtil.JsonSerializerOptionsNoIndent)!;

        Assert.That(item.TryGetExtensionData(out var extensionData), Is.True);
        Assert.That(extensionData!.ContainsKey("unknownField"), Is.True);
        Assert.That(JsonSerializer.Serialize(item, JsonUtil.JsonSerializerOptionsNoIndent), Does.Contain("\"unknownField\":5"));
    }

    [Test]
    public void AddToExtensionData_ValueIsWritten()
    {
        var item = new Item { Id = new MongoId(), Template = ItemTpl.AMMO_127X33_COPPER };

        item.AddToExtensionData("custom", "value");

        Assert.That(JsonSerializer.Serialize(item, JsonUtil.JsonSerializerOptionsIndented), Does.Contain("\"custom\": \"value\""));
    }
}
