using NUnit.Framework;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace UnitTests.Tests.Helpers;

[TestFixture]
public class ItemHelperMagazineTests
{
    private static readonly MongoId AirsoftPmag = new("6241c2c2117ad530666a5108");
    private static readonly MongoId M855 = new("54527a984bdc2d4e668b4567");

    private ItemHelper _itemHelper = default!;

    [SetUp]
    public void Setup()
    {
        _itemHelper = DI.GetInstance().GetService<ItemHelper>();
    }

    [Test]
    public void FillMagazineWithRandomCartridge_CartridgeTheMagazineRefuses_IsNotAdded()
    {
        var magTemplate = _itemHelper.GetItem(AirsoftPmag).Value!;
        List<Item> magazine = [new() { Id = new MongoId(), Template = AirsoftPmag }];
        var staticAmmo = new Dictionary<string, IEnumerable<StaticAmmoDetails>>
        {
            ["Caliber556x45NATO"] = [new StaticAmmoDetails { Tpl = M855, RelativeProbability = 1 }],
        };

        _itemHelper.FillMagazineWithRandomCartridge(magazine, magTemplate, staticAmmo);

        Assert.That(magazine, Has.Count.EqualTo(1));
    }
}
