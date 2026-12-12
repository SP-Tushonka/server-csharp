using NUnit.Framework;
using SPTarkov.Server.Core.Generators.Bot;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace UnitTests.Tests.Generators;

[TestFixture]
public class PlayerScavGeneratorTests
{
    [Test]
    public void MarkLoadoutFoundInRaid_ItemsWithAndWithoutUpd_FlagsEveryItem()
    {
        var inventory = new BotBaseInventory
        {
            Items =
            [
                new Item { Id = new MongoId(), Template = new MongoId() },
                new Item
                {
                    Id = new MongoId(),
                    Template = new MongoId(),
                    Upd = new Upd { StackObjectsCount = 18 },
                },
                new Item
                {
                    Id = new MongoId(),
                    Template = new MongoId(),
                    Upd = new Upd { SpawnedInSession = false },
                },
            ],
        };

        PlayerScavGenerator.MarkLoadoutFoundInRaid(inventory);

        Assert.That(inventory.Items.Select(item => item.Upd?.SpawnedInSession), Is.All.EqualTo(true));
        Assert.That(inventory.Items[1].Upd!.StackObjectsCount, Is.EqualTo(18));
    }
}
