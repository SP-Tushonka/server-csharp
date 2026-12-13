using NUnit.Framework;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Generators.Ragfair;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Ragfair;

namespace UnitTests.Tests.Services;

[TestFixture]
[NonParallelizable]
public class RagfairPriceServiceTests
{
    private static readonly MongoId CpcMod1 = new("5e4ac41886f77406a511c9a8");
    private static readonly MongoId Mp5 = new("5926bb2186f7744b1c6c6e60");
    private static readonly MongoId Mp5Stock = new("5926d3c686f77410de68ebc8");

    private static readonly Dictionary<string, MongoId> CpcInserts = new()
    {
        { "soft_armor_front", new MongoId("6575ef599c7cad336508e453") },
        { "soft_armor_back", new MongoId("6575ef6bf6a13a7b7100b093") },
        { "soft_armor_left", new MongoId("6575ef78da698a4e980677eb") },
        { "soft_armor_right", new MongoId("6575ef7f9c7cad336508e457") },
    };

    private RagfairPriceService _priceService = default!;
    private RagfairConfig _ragfairConfig = default!;
    private TemplateTable _templateTable = default!;
    private PresetHelper _presetHelper = default!;

    private readonly Dictionary<MongoId, double> _originalPrices = [];
    private bool _useHandbookPrice;

    [SetUp]
    public void Setup()
    {
        _priceService = DI.GetInstance().GetService<RagfairPriceService>();
        _ragfairConfig = DI.GetInstance().GetService<RagfairConfig>();
        _templateTable = DI.GetInstance().GetService<TemplateTable>();
        _presetHelper = DI.GetInstance().GetService<PresetHelper>();

        _useHandbookPrice = _ragfairConfig.Dynamic.GenerateBaseFleaPrices.UseHandbookPrice;
        _originalPrices.Clear();
        foreach (var (itemTpl, price) in _templateTable.Prices)
        {
            _originalPrices[itemTpl] = price;
        }
    }

    [TearDown]
    public void TearDown()
    {
        _ragfairConfig.Dynamic.GenerateBaseFleaPrices.UseHandbookPrice = _useHandbookPrice;
        _templateTable.Prices.Clear();
        foreach (var (itemTpl, price) in _originalPrices)
        {
            _templateTable.Prices[itemTpl] = price;
        }
    }

    [Test]
    public void GetDynamicOfferPriceForOffer_ArmorOnHandbookPrices_CountsItsInserts()
    {
        SwitchToHandbookPrices();
        var withInserts = CreateCpc();

        var shellOnly = _priceService.GetDynamicOfferPriceForOffer([withInserts[0]], Money.ROUBLES, false);
        var armor = _priceService.GetDynamicOfferPriceForOffer(withInserts, Money.ROUBLES, false);

        Assert.That(armor - shellOnly, Is.GreaterThan(40_000), "the four soft inserts are worth far more than the shell");
    }

    [Test]
    public void GetDynamicOfferPriceForOffer_WornInserts_LowerThePriceOfTheArmor()
    {
        SwitchToFilePrices();
        var armor = CreateCpc();
        var wornArmor = CreateCpc();
        foreach (var insert in wornArmor.Skip(1))
        {
            var maxDurability = _templateTable.Items[insert.Template].Properties!.MaxDurability!.Value;
            insert.Upd = new Upd
            {
                Repairable = new UpdRepairable { Durability = maxDurability * 0.4, MaxDurability = maxDurability },
            };
        }

        var price = 0d;
        var wornPrice = 0d;
        for (var i = 0; i < 200; i++)
        {
            price += _priceService.GetDynamicOfferPriceForOffer(armor, Money.ROUBLES, false);
            wornPrice += _priceService.GetDynamicOfferPriceForOffer(wornArmor, Money.ROUBLES, false);
        }

        Assert.That(wornPrice / price, Is.InRange(0.5, 0.8));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void GetDynamicOfferPriceForOffer_EveryItemOnTheFlea_CostsAtLeastWhatATraderPays(bool isPackOffer)
    {
        SwitchToFilePrices();
        var traderHelper = DI.GetInstance().GetService<TraderHelper>();

        List<string> tooCheap = [];
        foreach (var offerItems in DI.GetInstance().GetService<RagfairAssortGenerator>().GenerateRagfairAssortItems())
        {
            var rootTemplate = offerItems[0].Template;
            if (!_templateTable.Items[rootTemplate].Properties!.CanSellOnRagfair)
            {
                continue;
            }

            var handbookPrice = offerItems.Sum(item => _priceService.GetStaticPriceForItem(item.Template) ?? 0);
            var traderPrice = handbookPrice * traderHelper.GetHighestTraderBuyPercent(rootTemplate) / 100;
            var price = _priceService.GetDynamicOfferPriceForOffer(offerItems, Money.ROUBLES, isPackOffer);
            if (price < traderPrice)
            {
                tooCheap.Add($"{rootTemplate} {price} {traderPrice}");
            }
        }

        Assert.That(tooCheap, Is.Empty);
    }

    [Test]
    public void GetDynamicOfferPriceForOffer_AmmoPackWithItsRounds_CostsTheSameAsWithout()
    {
        SwitchToFilePrices();
        _templateTable.Prices[ItemTpl.AMMO_556X45_M855A1] = 10_000_000;
        var box = new Item { Id = new MongoId(), Template = ItemTpl.AMMOBOX_556X45_M855A1_100RND };
        var rounds = new Item
        {
            Id = new MongoId(),
            Template = ItemTpl.AMMO_556X45_M855A1,
            ParentId = box.Id.ToString(),
            SlotId = "cartridges",
            Upd = new Upd { StackObjectsCount = 100 },
        };

        Assert.That(_priceService.GetDynamicOfferPriceForOffer([box, rounds], Money.ROUBLES, false), Is.LessThan(10_000_000));
    }

    [Test]
    public void GetFleaPriceForItem_AmmoBoxOnHandbookPrices_IncludesItsCartridges()
    {
        SwitchToHandbookPrices();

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

    [Test]
    public void Prices_EveryItemInTheHandbook_HasAFleaPrice()
    {
        var missing = new List<string>();
        foreach (var (itemTpl, item) in _templateTable.Items)
        {
            if (item.Type == "Item" && _priceService.GetStaticPriceForItem(itemTpl) > 0 && !_templateTable.Prices.ContainsKey(itemTpl))
            {
                missing.Add(itemTpl.ToString());
            }
        }

        Assert.That(missing, Is.Empty);
    }

    [Test]
    public void GetWeaponPriceWithMods_DefaultWeapon_IsTheFleaPriceOfTheWeapon()
    {
        SwitchToFilePrices();

        Assert.That(_priceService.GetWeaponPriceWithMods(GetDefaultMp5()), Is.EqualTo(_priceService.GetFleaPriceForItem(Mp5)));
    }

    [Test]
    public void GetWeaponPriceWithMods_StockRemoved_LosesThePriceOfTheStock()
    {
        SwitchToFilePrices();
        var weapon = GetDefaultMp5();
        weapon.RemoveAll(item => item.Template == Mp5Stock);

        var expected = _priceService.GetFleaPriceForItem(Mp5) - _priceService.GetFleaPriceForItem(Mp5Stock);
        Assert.That(_priceService.GetWeaponPriceWithMods(weapon), Is.EqualTo(expected));
    }

    [Test]
    public void GetWeaponPriceWithMods_ModAdded_GainsThePriceOfTheMod()
    {
        SwitchToFilePrices();
        var weapon = GetDefaultMp5();
        weapon.Add(
            new Item
            {
                Id = new MongoId(),
                Template = Mp5Stock,
                ParentId = weapon[0].Id.ToString(),
                SlotId = "mod_stock_000",
            }
        );

        var expected = _priceService.GetFleaPriceForItem(Mp5) + _priceService.GetFleaPriceForItem(Mp5Stock);
        Assert.That(_priceService.GetWeaponPriceWithMods(weapon), Is.EqualTo(expected));
    }

    [Test]
    public void GetWeaponPriceWithMods_BareReceiver_IsNeverBelowTheHandbookPrice()
    {
        SwitchToFilePrices();
        _templateTable.Prices[Mp5] = 1;

        Assert.That(_priceService.GetWeaponPriceWithMods([GetDefaultMp5()[0]]), Is.EqualTo(_priceService.GetStaticPriceForItem(Mp5)));
    }

    private static List<Item> CreateCpc()
    {
        var root = new Item { Id = new MongoId(), Template = CpcMod1 };
        List<Item> items = [root];
        foreach (var (slot, template) in CpcInserts)
        {
            items.Add(
                new Item
                {
                    Id = new MongoId(),
                    Template = template,
                    ParentId = root.Id.ToString(),
                    SlotId = slot,
                }
            );
        }

        return items;
    }

    private List<Item> GetDefaultMp5()
    {
        return _presetHelper.GetDefaultPreset(Mp5)!.Items;
    }

    private void SwitchToFilePrices()
    {
        _ragfairConfig.Dynamic.GenerateBaseFleaPrices.UseHandbookPrice = false;
    }

    private void SwitchToHandbookPrices()
    {
        _ragfairConfig.Dynamic.GenerateBaseFleaPrices.UseHandbookPrice = true;
        _priceService.RefreshStaticPrices();
        _priceService.ReplaceFleaBasePrices();
    }
}
