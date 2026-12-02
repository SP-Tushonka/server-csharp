using System.Text.Json;
using NUnit.Framework;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Services.Profile;

namespace UnitTests.Tests.Extensions;

[TestFixture]
public class CartridgePositionTests
{
    private static readonly MongoId MagazineId = new();

    [Test]
    public void RemoveItem_MiddleStackOfMagazine_LeavesNoGap()
    {
        var stacks = CreateStacks(Disk(0), Disk(1), Disk(2));
        var pmc = CreatePmc(stacks);

        DI.GetInstance().GetService<InventoryHelper>().RemoveItem(pmc, stacks[1].Id, new MongoId());

        Assert.That(Positions(pmc), Is.EqualTo(new[] { 0, 1 }));
        Assert.That(pmc.Inventory!.Items!.Single(item => item.Id == stacks[2].Id).GetCartridgePosition(), Is.EqualTo(1));
    }

    [Test]
    public void FixCartridgePositions_GapLeftByHandIn_ClosesIt()
    {
        var pmc = CreatePmc(CreateStacks(Disk(0), Disk(2)));

        DI.GetInstance().GetService<ProfileFixerService>().FixCartridgePositions(pmc);

        Assert.That(Positions(pmc), Is.EqualTo(new[] { 0, 1 }));
    }

    [Test]
    public void FixCartridgePositions_IntactMagazine_LeavesItUntouched()
    {
        var stacks = CreateStacks(null, Disk(1), Disk(2));
        var locations = stacks.Select(stack => stack.Location).ToList();

        DI.GetInstance().GetService<ProfileFixerService>().FixCartridgePositions(CreatePmc(stacks));

        Assert.That(stacks.Select(stack => stack.Location), Is.EqualTo(locations));
    }

    [Test]
    public void FixCartridgePositions_StackWithoutLocation_KeepsItAtTheBottom()
    {
        var pmc = CreatePmc(CreateStacks(null, 2));

        DI.GetInstance().GetService<ProfileFixerService>().FixCartridgePositions(pmc);

        var items = pmc.Inventory!.Items!;
        Assert.That(items[1].Location, Is.Null);
        Assert.That(items[2].GetCartridgePosition(), Is.EqualTo(1));
    }

    private static object Disk(int position)
    {
        return JsonDocument.Parse(position.ToString()).RootElement.Clone();
    }

    private static List<Item> CreateStacks(params object?[] locations)
    {
        return locations
            .Select(location => new Item
            {
                Id = new MongoId(),
                Template = ItemTpl.AMMO_9X19_PST,
                ParentId = MagazineId.ToString(),
                SlotId = "cartridges",
                Location = location,
                Upd = new Upd { StackObjectsCount = 5 },
            })
            .ToList();
    }

    private static PmcData CreatePmc(List<Item> stacks)
    {
        List<Item> items = [new Item { Id = MagazineId, Template = ItemTpl.MAGAZINE_9X19_MP5_30RND }];
        items.AddRange(stacks);

        return new PmcData
        {
            Inventory = new BotBaseInventory { Items = items },
            InsuredItems = [],
        };
    }

    private static int[] Positions(PmcData pmc)
    {
        return pmc.Inventory!.Items!.Where(item => item.SlotId == "cartridges")
            .Select(item => item.GetCartridgePosition())
            .Order()
            .ToArray();
    }
}
