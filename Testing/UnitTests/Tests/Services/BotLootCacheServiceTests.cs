using NUnit.Framework;
using SPTarkov.Server.Core.Generators.Bot;
using SPTarkov.Server.Core.Generators.Loot;
using SPTarkov.Server.Core.Helpers.Bot;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Bots;
using SPTarkov.Server.Core.Services.Bot;

namespace UnitTests.Tests.Services;

[TestFixture]
public class BotLootCacheServiceTests
{
    private static readonly MongoId Esmarch = new("5e831507ea0a7c419c2f9bd9");
    private static readonly MongoId Bandage = new("544fb25a4bdc2dfb738b4567");
    private static readonly MongoId LightBulb = new("5d1b392c86f77425243e98fe");

    private BotLootCacheService _service = default!;

    [SetUp]
    public void Setup()
    {
        _service = DI.GetInstance().GetService<BotLootCacheService>();
        _service.ClearCache();
    }

    [TearDown]
    public void TearDown()
    {
        _service.ClearCache();
    }

    [Test]
    public void GetLootFromCache_ItemInSeveralContainers_AddsUpItsWeights()
    {
        var pool = _service.GetLootFromCache("assault", false, LootCacheType.HealingItems, ScavTemplate());

        Assert.That(pool, Is.EquivalentTo(new Dictionary<MongoId, double> { [Esmarch] = 15, [Bandage] = 4 }));
    }

    [Test]
    public void GetLootFromCache_ContainerPool_KeepsItsOwnWeights()
    {
        var template = ScavTemplate();

        var backpack = _service.GetLootFromCache("assault", false, LootCacheType.Backpack, template);
        var pockets = _service.GetLootFromCache("assault", false, LootCacheType.Pocket, template);

        Assert.That(backpack, Is.EquivalentTo(new Dictionary<MongoId, double> { [LightBulb] = 2 }));
        Assert.That(pockets, Is.EquivalentTo(new Dictionary<MongoId, double> { [LightBulb] = 9 }));
    }

    [Test]
    public void GetLootFromCache_Pmc_KeepsTheBackpackWeights()
    {
        var generator = DI.GetInstance().GetService<PMCLootGenerator>();
        var backpack = generator.GeneratePMCBackpackLootPool("pmcusec");
        var pockets = generator.GeneratePMCPocketLootPool("pmcusec");

        var meds = _service.GetLootFromCache("pmcusec", true, LootCacheType.HealingItems, Template("pmcusec"));

        var inBoth = meds.Where(item => backpack.ContainsKey(item.Key) && pockets.ContainsKey(item.Key)).ToList();
        Assert.That(inBoth, Is.Not.Empty);
        Assert.That(inBoth.Select(item => item.Value), Is.EqualTo(inBoth.Select(item => backpack[item.Key])));
    }

    private static BotType ScavTemplate()
    {
        var template = Template("assault");
        var items = template.BotInventory.Items;
        items.Backpack = new Dictionary<MongoId, double> { [Esmarch] = 3, [LightBulb] = 2 };
        items.Pockets = new Dictionary<MongoId, double>
        {
            [Esmarch] = 5,
            [Bandage] = 4,
            [LightBulb] = 9,
        };
        items.TacticalVest = new Dictionary<MongoId, double> { [Esmarch] = 7 };

        return template;
    }

    private static BotType Template(string role)
    {
        var template = DI.GetInstance().GetService<BotHelper>().GetBotTemplate(role)!;

        return DI.GetInstance().GetService<BotGenerator>().CloneBotTemplate(template, "normal")!;
    }
}
