using NUnit.Framework;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;

namespace UnitTests.Tests.Helpers;

[TestFixture]
public class ItemHelperReparentTests
{
    private ItemHelper _itemHelper = default!;

    [SetUp]
    public void Setup()
    {
        _itemHelper = DI.GetInstance().GetService<ItemHelper>();
    }

    [Test]
    public void ReparentItemAndChildren_KeepsHierarchyWithNewIds()
    {
        var root = new Item
        {
            Id = new MongoId(),
            Template = ItemTpl.AMMOBOX_127X33_COPPER_20RND,
            ParentId = "hideout",
            SlotId = "hideout",
        };
        var mount = new Item
        {
            Id = new MongoId(),
            Template = ItemTpl.AMMO_127X33_COPPER,
            ParentId = root.Id,
            SlotId = "mod_handguard",
        };
        var sight = new Item
        {
            Id = new MongoId(),
            Template = ItemTpl.AMMO_127X33_COPPER,
            ParentId = mount.Id,
            SlotId = "mod_scope",
        };
        var grip = new Item
        {
            Id = new MongoId(),
            Template = ItemTpl.AMMO_127X33_COPPER,
            ParentId = mount.Id,
            SlotId = "mod_foregrip",
        };
        var oldIds = new HashSet<MongoId> { root.Id, mount.Id, sight.Id, grip.Id };
        var newRoot = new Item { Id = new MongoId(), Template = root.Template };

        var result = _itemHelper.ReparentItemAndChildren(newRoot, [root, mount, sight, grip]);

        Assert.That(result[0], Is.SameAs(newRoot));
        Assert.That(result.Skip(1).Select(item => item.Id).Any(oldIds.Contains), Is.False);
        Assert.That(result.Select(item => item.Id).Distinct().Count(), Is.EqualTo(4));
        Assert.That(result[1].ParentId, Is.EqualTo(newRoot.Id.ToString()));
        Assert.That(result[2].ParentId, Is.EqualTo(result[1].Id.ToString()));
        Assert.That(result[3].ParentId, Is.SameAs(result[2].ParentId));
    }
}
