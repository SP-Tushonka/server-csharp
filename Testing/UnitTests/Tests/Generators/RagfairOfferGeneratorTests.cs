using NUnit.Framework;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Generators.Ragfair;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Ragfair;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Utils;

namespace UnitTests.Tests.Generators;

[TestFixture]
[NonParallelizable]
public class RagfairOfferGeneratorTests
{
    private const int OfferCount = 200;
    private static readonly MongoId Salewa = new("544fb45d4bdc2dee738b4568");
    private static readonly MongoId AltynHelmet = new("5aa7e276e5b5b000171d0647");
    private static readonly MongoId AltynFaceShield = new("5aa7e373e5b5b000137b76f0");
    private static readonly MongoId ElaphrosPlate = new("656fb0bd7c2d57afe200c0dc");

    private RagfairOfferGenerator _generator;
    private RagfairOfferHolder _offerHolder;
    private Dynamic _config;

    private readonly Dictionary<MongoId, double> _conditionChances = [];
    private double _barterChance;
    private double _packChance;

    [SetUp]
    public void SetUp()
    {
        _generator = DI.GetInstance().GetService<RagfairOfferGenerator>();
        _offerHolder = DI.GetInstance().GetService<RagfairOfferHolder>();
        _config = DI.GetInstance().GetService<RagfairConfig>().Dynamic;

        _barterChance = _config.Barter.ChancePercent;
        _packChance = _config.Pack.ChancePercent;
        _config.Barter.ChancePercent = 0;
        _config.Pack.ChancePercent = 0;
        foreach (var (type, condition) in _config.Condition)
        {
            _conditionChances[type] = condition.ConditionChance;
        }
    }

    [TearDown]
    public void TearDown()
    {
        _config.Barter.ChancePercent = _barterChance;
        _config.Pack.ChancePercent = _packChance;
        foreach (var (type, chance) in _conditionChances)
        {
            _config.Condition[type].ConditionChance = chance;
        }
    }

    [Test]
    public void GenerateDynamicOffers_WornMeds_RollsDifferentAmountsWithinTheConfig()
    {
        SetConditionChance(1);
        var limits = _config.Condition[BaseClasses.MEDS].Max;

        HashSet<double> amounts = [];
        foreach (var items in GenerateOffers(Salewa, () => [CreateItem(Salewa)]))
        {
            var hpResource = items[0].Upd!.MedKit!.HpResource!.Value;
            Assert.That(hpResource, Is.InRange(400 * limits.Min, 400 * limits.Max));
            amounts.Add(hpResource);
        }

        Assert.That(amounts, Has.Count.GreaterThan(20));
    }

    [Test]
    public void GenerateDynamicOffers_WornPlates_UsesThePlateCondition()
    {
        SetConditionChance(1);
        var maxDurability = DI.GetInstance().GetService<ItemHelper>().GetItem(ElaphrosPlate).Value!.Properties!.MaxDurability!.Value;
        var lowest = Math.Floor(maxDurability * _config.Condition[BaseClasses.ARMOR_PLATE].Max.Min);

        foreach (var items in GenerateOffers(ElaphrosPlate, () => [CreateItem(ElaphrosPlate)]))
        {
            Assert.That(items[0].Upd!.Repairable!.MaxDurability, Is.InRange(lowest, maxDurability));
        }
    }

    [Test]
    public void GenerateDynamicOffers_WornHelmets_AddsHitsToSomeVisors()
    {
        SetConditionChance(1);

        var damaged = 0;
        foreach (var items in GenerateOffers(AltynHelmet, CreateHelmetWithVisor))
        {
            Assert.That(items[0].Upd!.FaceShield, Is.Null);

            var hits = items[1].Upd?.FaceShield?.Hits;
            if (hits is not null)
            {
                Assert.That(hits, Is.InRange(1, 3));
                damaged++;
            }
        }

        Assert.That(damaged, Is.InRange(20, 90));
    }

    [Test]
    public void GenerateDynamicOffers_ReplacingAWornOffer_ClearsTheOldWear()
    {
        SetConditionChance(0);

        foreach (var items in GenerateOffers(AltynHelmet, CreateWornHelmet))
        {
            Assert.That(items[1].Upd?.FaceShield, Is.Null);
            Assert.That(items[1].Upd?.Repairable, Is.Null);
        }
    }

    private void SetConditionChance(double chance)
    {
        foreach (var condition in _config.Condition.Values)
        {
            condition.ConditionChance = chance;
        }
    }

    private List<List<Item>> GenerateOffers(MongoId tpl, Func<List<Item>> createItems)
    {
        RemovePlayerOffers(tpl);

        // The flea drops offers above a limit per item, so one offer is made at a time
        List<List<Item>> generated = [];
        for (var i = 0; i < OfferCount; i++)
        {
            _generator.GenerateDynamicOffers([createItems()]);

            var offers = RemovePlayerOffers(tpl);
            Assert.That(offers, Has.Count.EqualTo(1));
            generated.Add(offers[0].Items!);
        }

        return generated;
    }

    private List<RagfairOffer> RemovePlayerOffers(MongoId tpl)
    {
        List<RagfairOffer> playerOffers = [];
        foreach (var offer in _offerHolder.GetOffersByTemplate(tpl) ?? [])
        {
            if (offer.IsFakePlayerOffer())
            {
                playerOffers.Add(offer);
            }
        }

        foreach (var offer in playerOffers)
        {
            _offerHolder.RemoveOffer(offer.Id);
        }

        return playerOffers;
    }

    private static Item CreateItem(MongoId tpl)
    {
        return new Item
        {
            Id = new MongoId(),
            Template = tpl,
            Upd = new Upd { StackObjectsCount = 1 },
        };
    }

    private static List<Item> CreateHelmetWithVisor()
    {
        var helmet = CreateItem(AltynHelmet);

        return
        [
            helmet,
            new Item
            {
                Id = new MongoId(),
                Template = AltynFaceShield,
                ParentId = helmet.Id,
                SlotId = "mod_equipment",
            },
        ];
    }

    private static List<Item> CreateWornHelmet()
    {
        var items = CreateHelmetWithVisor();
        items[1].Upd = new Upd
        {
            FaceShield = new UpdFaceShield { Hits = 2 },
            Repairable = new UpdRepairable { Durability = 5, MaxDurability = 10 },
        };

        return items;
    }
}
