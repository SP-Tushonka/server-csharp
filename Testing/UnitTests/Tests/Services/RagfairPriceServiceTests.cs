using NUnit.Framework;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Services.Ragfair;

namespace UnitTests.Tests.Services;

[TestFixture]
public class RagfairPriceServiceTests
{
    private static readonly MongoId CpcMod1 = new("5e4ac41886f77406a511c9a8");

    private static readonly Dictionary<string, MongoId> CpcInserts = new()
    {
        { "soft_armor_front", new MongoId("6575ef599c7cad336508e453") },
        { "soft_armor_back", new MongoId("6575ef6bf6a13a7b7100b093") },
        { "soft_armor_left", new MongoId("6575ef78da698a4e980677eb") },
        { "soft_armor_right", new MongoId("6575ef7f9c7cad336508e457") },
    };

    private RagfairPriceService _priceService = default!;
    private RagfairConfig _ragfairConfig = default!;

    [SetUp]
    public void Setup()
    {
        _priceService = DI.GetInstance().GetService<RagfairPriceService>();
        _ragfairConfig = DI.GetInstance().GetService<RagfairConfig>();
    }

    [Test]
    public void GetDynamicOfferPriceForOffer_ArmorOnHandbookPrices_CountsItsInserts()
    {
        Assume.That(_ragfairConfig.Dynamic.GenerateBaseFleaPrices.UseHandbookPrice, Is.True);
        var root = new Item { Id = new MongoId(), Template = CpcMod1 };
        var withInserts = new List<Item> { root };
        foreach (var (slot, template) in CpcInserts)
        {
            withInserts.Add(
                new Item
                {
                    Id = new MongoId(),
                    Template = template,
                    ParentId = root.Id.ToString(),
                    SlotId = slot,
                }
            );
        }

        var shellOnly = _priceService.GetDynamicOfferPriceForOffer([root], Money.ROUBLES, false);
        var armor = _priceService.GetDynamicOfferPriceForOffer(withInserts, Money.ROUBLES, false);

        Assert.That(armor - shellOnly, Is.GreaterThan(40_000), "the four soft inserts are worth far more than the shell");
    }

    [Test]
    public void GetFleaPriceForItem_AmmoBoxOnHandbookPrices_IncludesItsCartridges()
    {
        Assume.That(_ragfairConfig.Dynamic.GenerateBaseFleaPrices.UseHandbookPrice, Is.True);

        var box = _priceService.GetFleaPriceForItem(ItemTpl.AMMOBOX_556X45_M855A1_100RND);
        var cartridge = _priceService.GetStaticPriceForItem(ItemTpl.AMMO_556X45_M855A1) ?? 0;

        Assert.That(box, Is.GreaterThan(100 * cartridge), "the box holds 100 rounds");
    }

    [Test]
    public void GetFleaPriceForItem_ItemWithAnOverride_UsesTheOverride()
    {
        Assume.That(_ragfairConfig.Dynamic.ItemPriceOverrideRouble, Is.Not.Empty);

        foreach (var (itemTpl, price) in _ragfairConfig.Dynamic.ItemPriceOverrideRouble)
        {
            Assert.That(_priceService.GetFleaPriceForItem(itemTpl), Is.EqualTo(price), itemTpl.ToString());
        }
    }
}
