using NUnit.Framework;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Ragfair;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Ragfair;
using SPTarkov.Server.Core.Utils;

namespace UnitTests.Tests.Controllers;

[TestFixture]
[NonParallelizable]
public class RagfairControllerTests
{
    private static readonly MongoId Ledx = ItemTpl.BARTER_LEDX_SKIN_TRANSILLUMINATOR;

    private RagfairController _controller = default!;
    private RagfairOfferHolder _offerHolder = default!;
    private RagfairOfferService _offerService = default!;
    private RagfairConfig _ragfairConfig = default!;

    [SetUp]
    public void SetUp()
    {
        _controller = DI.GetInstance().GetService<RagfairController>();
        _offerHolder = DI.GetInstance().GetService<RagfairOfferHolder>();
        _offerService = DI.GetInstance().GetService<RagfairOfferService>();
        _ragfairConfig = DI.GetInstance().GetService<RagfairConfig>();
        RemoveOffers();
    }

    [TearDown]
    public void TearDown()
    {
        RemoveOffers();
        _ragfairConfig.Dynamic.ItemPriceMultiplier.Remove(Ledx);
    }

    [Test]
    public void GetItemMinAvgMaxFleaPriceValues_HighestOfferFirst_FindsTheLowestAndHighest()
    {
        _offerService.AddOffer(CreateOffer(OfferCreator.FakePlayer, 3000));
        _offerService.AddOffer(CreateOffer(OfferCreator.FakePlayer, 2000));
        _offerService.AddOffer(CreateOffer(OfferCreator.FakePlayer, 1000));

        AssertPrices(1000, 2000, 3000);
    }

    [Test]
    public void GetItemMinAvgMaxFleaPriceValues_PackOffer_UsesThePriceOfOneItem()
    {
        var pack = CreateOffer(OfferCreator.FakePlayer, 1000);
        pack.SellInOnePiece = true;
        pack.Quantity = 10;
        pack.Items![0].Upd!.StackObjectsCount = 10;
        _offerService.AddOffer(pack);

        AssertPrices(1000, 1000, 1000);
    }

    [Test]
    public void GetItemMinAvgMaxFleaPriceValues_OnlyTraderOffers_UsesThePriceTable()
    {
        _ragfairConfig.Dynamic.ItemPriceMultiplier[Ledx] = 2;
        _offerService.AddOffer(CreateOffer(OfferCreator.Trader, 1000));
        var price = DI.GetInstance().GetService<TemplateTable>().Prices[Ledx] * 2;

        AssertPrices(price, price, price);
    }

    private void AssertPrices(double min, double average, double max)
    {
        var prices = _controller.GetItemMinAvgMaxFleaPriceValues(new GetMarketPriceRequestData { TemplateId = Ledx });

        Assert.That(prices.Min, Is.EqualTo(min));
        Assert.That(prices.Avg, Is.EqualTo(average));
        Assert.That(prices.Max, Is.EqualTo(max));
    }

    private void RemoveOffers()
    {
        foreach (var offer in (_offerHolder.GetOffersByTemplate(Ledx) ?? []).ToList())
        {
            _offerHolder.RemoveOffer(offer.Id);
        }
    }

    private static RagfairOffer CreateOffer(OfferCreator creator, double price)
    {
        var rootItem = new Item
        {
            Id = new MongoId(),
            Template = Ledx,
            ParentId = "hideout",
            SlotId = "hideout",
            Upd = new Upd { StackObjectsCount = 1 },
        };

        return new RagfairOffer
        {
            Id = new MongoId(),
            CreatedBy = creator,
            User = new RagfairOfferUser { Id = new MongoId(), MemberType = MemberCategory.Default },
            Root = rootItem.Id,
            Items = [rootItem],
            Requirements = [new OfferRequirement { TemplateId = Money.ROUBLES, Count = price }],
            RequirementsCost = price,
            SummaryCost = price,
            Quantity = 1,
        };
    }
}
