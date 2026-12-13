using NUnit.Framework;
using SPTarkov.Server.Core.Helpers.Ragfair;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Ragfair;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Services.Ragfair;
using SPTarkov.Server.Core.Utils;

namespace UnitTests.Tests.Helpers;

[TestFixture]
[NonParallelizable]
public class RagfairOfferHelperTests
{
    private static readonly MongoId Ledx = ItemTpl.BARTER_LEDX_SKIN_TRANSILLUMINATOR;

    private RagfairOfferHelper _offerHelper = default!;
    private RagfairOfferService _offerService = default!;
    private TimeUtil _timeUtil = default!;

    [SetUp]
    public void SetUp()
    {
        _offerHelper = DI.GetInstance().GetService<RagfairOfferHelper>();
        _offerService = DI.GetInstance().GetService<RagfairOfferService>();
        _timeUtil = DI.GetInstance().GetService<TimeUtil>();
    }

    [TestCase(null, null, true)]
    [TestCase(5, null, true)]
    [TestCase(6, null, false)]
    [TestCase(null, 5, true)]
    [TestCase(null, 4, false)]
    public void GetValidOffers_QuantityFilter_UsesTheAmountOnOffer(int? from, int? to, bool expected)
    {
        Assert.That(IsFound(CreateOffer(_timeUtil.GetTimeStamp() + 600), from, to), Is.EqualTo(expected));
    }

    [Test]
    public void GetValidOffers_OfferHasEnded_IsHidden()
    {
        Assert.That(IsFound(CreateOffer(_timeUtil.GetTimeStamp() - 5), null, null), Is.False);
    }

    private bool IsFound(RagfairOffer offer, int? quantityFrom, int? quantityTo)
    {
        _offerService.AddOffer(offer);
        var search = new SearchRequestData
        {
            BuildItems = [],
            ConditionFrom = 0,
            ConditionTo = 100,
            QuantityFrom = quantityFrom,
            QuantityTo = quantityTo,
        };
        var pmc = new PmcData { Info = new Info { Level = 40 } };

        var found = _offerHelper.GetValidOffers(search, [Ledx], [], pmc).Contains(offer);
        _offerService.RemoveOfferById(offer.Id);

        return found;
    }

    private static RagfairOffer CreateOffer(long endTime)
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
            CreatedBy = OfferCreator.FakePlayer,
            User = new RagfairOfferUser { Id = new MongoId(), MemberType = MemberCategory.Default },
            Root = rootItem.Id,
            Items = [rootItem],
            Requirements = [new OfferRequirement { TemplateId = Money.ROUBLES, Count = 1000 }],
            RequirementsCost = 1000,
            SummaryCost = 1000,
            StartTime = endTime - 3600,
            EndTime = endTime,
            Quantity = 5,
        };
    }
}
