using NUnit.Framework;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Helpers.Ragfair;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Eft.Ragfair;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Services.Ragfair;
using SPTarkov.Server.Core.Utils;

namespace UnitTests.Tests.Services;

[TestFixture]
public class RagfairOfferServiceTests
{
    private const string GoodsReturnedTemplate = "5bdabfe486f7743e1665df6e 0";

    private RagfairServer _ragfairServer = default!;
    private RagfairOfferService _offerService = default!;
    private RagfairOfferHolder _offerHolder = default!;
    private SaveServer _saveServer = default!;
    private TimeUtil _timeUtil = default!;

    [SetUp]
    public void Setup()
    {
        _ragfairServer = DI.GetInstance().GetService<RagfairServer>();
        _offerService = DI.GetInstance().GetService<RagfairOfferService>();
        _offerHolder = DI.GetInstance().GetService<RagfairOfferHolder>();
        _saveServer = DI.GetInstance().GetService<SaveServer>();
        _timeUtil = DI.GetInstance().GetService<TimeUtil>();
    }

    [Test]
    public async Task Update_ExpiredPlayerOfferBelowThreshold_ReturnsItemsByMail()
    {
        var sessionId = await CreateUsec();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        var offer = CreateOffer(pmc.Id!.Value, _timeUtil.GetTimeStamp() - 10);
        pmc.RagfairInfo!.Offers!.Add(offer);
        _offerService.AddOffer(offer);

        _ragfairServer.Update();

        Assert.That(pmc.RagfairInfo.Offers, Does.Not.Contain(offer));
        Assert.That(_offerHolder.GetOfferById(offer.Id), Is.Null);

        var returned = ReturnedMessages(sessionId);
        Assert.That(returned, Has.Count.EqualTo(1));
        Assert.That(returned[0].Items!.Data!.Single().Template, Is.EqualTo(offer.Items![0].Template));
    }

    [Test]
    public async Task Update_ActivePlayerOffer_StaysListed()
    {
        var sessionId = await CreateUsec();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        var offer = CreateOffer(pmc.Id!.Value, _timeUtil.GetTimeStamp() + 3600);
        pmc.RagfairInfo!.Offers!.Add(offer);
        _offerService.AddOffer(offer);

        _ragfairServer.Update();

        Assert.That(pmc.RagfairInfo.Offers, Does.Contain(offer));
        Assert.That(_offerHolder.GetOfferById(offer.Id), Is.Not.Null);
        Assert.That(ReturnedMessages(sessionId), Is.Empty);

        _offerHolder.RemoveOffer(offer.Id);
    }

    [Test]
    public async Task Update_ExpiredOfferWithPartialSale_ReturnsOnlyUnsoldItems()
    {
        var sessionId = await CreateUsec();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        var offer = CreateOffer(pmc.Id!.Value, _timeUtil.GetTimeStamp() + 3600, 10);
        pmc.RagfairInfo!.Offers!.Add(offer);
        _offerService.AddOffer(offer);

        DI.GetInstance().GetService<RagfairOfferHelper>().CompleteOffer(sessionId, offer, 3);
        offer.EndTime = _timeUtil.GetTimeStamp() - 10;
        _ragfairServer.Update();

        var returnedItems = ReturnedMessages(sessionId).SelectMany(message => message.Items!.Data!);
        Assert.That(returnedItems.Sum(item => item.Upd?.StackObjectsCount ?? 1), Is.EqualTo(7));
    }

    [TestCase("standard", 3)]
    [TestCase("edge_of_darkness", 7)]
    [TestCase("eod_tue_edition", 14)]
    public async Task CompleteOffer_PaymentMail_StaysCollectableByEdition(string gameVersion, int days)
    {
        var sessionId = await CreateUsec();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Info!.GameVersion = gameVersion;
        var offer = CreateOffer(pmc.Id!.Value, _timeUtil.GetTimeStamp() + 3600);

        DI.GetInstance().GetService<RagfairOfferHelper>().CompleteOffer(sessionId, offer, 1);

        var payment = _saveServer.GetProfile(sessionId).DialogueRecords![Traders.RAGMAN].Messages!.Single();
        Assert.That(payment.MaxStorageTime, Is.EqualTo(days * 24 * 3600));
    }

    [Test]
    public async Task ExtendOffer_AfterPartialSale_ChargesTheRenewFeeForUnsoldItems()
    {
        var sessionId = await CreateUsec();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        var offer = CreateOffer(pmc.Id!.Value, _timeUtil.GetTimeStamp() + 3600, 10);
        pmc.RagfairInfo!.Offers!.Add(offer);
        _offerService.AddOffer(offer);
        pmc.Inventory!.Items!.Add(
            new Item
            {
                Id = new MongoId(),
                Template = Money.ROUBLES,
                ParentId = pmc.Inventory.Stash.ToString(),
                SlotId = "hideout",
                Upd = new Upd { StackObjectsCount = 100000 },
            }
        );

        DI.GetInstance().GetService<RagfairOfferHelper>().CompleteOffer(sessionId, offer, 3);
        var roublesBefore = Roubles(pmc);

        DI.GetInstance()
            .GetService<RagfairController>()
            .ExtendOffer(new ExtendOfferRequestData { OfferId = offer.Id.ToString(), RenewalTime = 2 }, sessionId);

        _offerHolder.RemoveOffer(offer.Id);
        Assert.That(roublesBefore - Roubles(pmc), Is.EqualTo(210));
    }

    [Test]
    public async Task ProcessOffersOnProfile_PartOfAStackSold_CountsEverySoldItem()
    {
        var sessionId = await CreateUsec();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        var now = _timeUtil.GetTimeStamp();
        var offer = CreateOffer(pmc.Id!.Value, now + 3600, 10);
        offer.SellResults = [new SellResult { SellTime = now - 5, Amount = 4 }, new SellResult { SellTime = now + 600, Amount = 6 }];
        pmc.RagfairInfo!.Offers!.Add(offer);
        _offerService.AddOffer(offer);
        var sellSum = pmc.RagfairInfo.SellSum ?? 0;
        var rating = pmc.RagfairInfo.Rating ?? 0;

        DI.GetInstance().GetService<RagfairOfferHelper>().ProcessOffersOnProfile(sessionId);

        _offerHolder.RemoveOffer(offer.Id);
        Assert.That(offer.Quantity, Is.EqualTo(6));
        Assert.That(offer.SellResults, Has.Count.EqualTo(1));
        Assert.That(pmc.RagfairInfo.SellSum - sellSum, Is.EqualTo(4000));
        Assert.That(pmc.RagfairInfo.Rating - rating, Is.EqualTo(0.0008).Within(0.0000001));
    }

    [Test]
    public async Task Update_SalesDueBeforeTheOfferEnded_ArePaidAndTheRestIsReturned()
    {
        var sessionId = await CreateUsec();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        var endTime = _timeUtil.GetTimeStamp() - 60;
        var offer = CreateOffer(pmc.Id!.Value, endTime, 10);
        offer.SellResults =
        [
            new SellResult { SellTime = endTime - 30, Amount = 4 },
            new SellResult { SellTime = endTime - 20, Amount = 3 },
            new SellResult { SellTime = endTime + 10, Amount = 3 },
        ];
        pmc.RagfairInfo!.Offers!.Add(offer);
        _offerService.AddOffer(offer);
        var sellSum = pmc.RagfairInfo.SellSum ?? 0;

        DI.GetInstance().GetService<RagfairOfferHelper>().ProcessOffersOnProfile(sessionId);
        _ragfairServer.Update();

        var returnedItems = ReturnedMessages(sessionId).SelectMany(message => message.Items!.Data!);
        Assert.That(returnedItems.Sum(item => item.Upd?.StackObjectsCount ?? 1), Is.EqualTo(3));
        Assert.That(pmc.RagfairInfo.SellSum - sellSum, Is.EqualTo(7000));
    }

    [Test]
    public async Task Update_OfferEndedUnsold_LowersTheRatingByTheUnsoldValue()
    {
        var sessionId = await CreateUsec();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        var offer = CreateOffer(pmc.Id!.Value, _timeUtil.GetTimeStamp() - 10, 10);
        pmc.RagfairInfo!.Offers!.Add(offer);
        _offerService.AddOffer(offer);
        var notSellSum = pmc.RagfairInfo.NotSellSum ?? 0;
        var rating = pmc.RagfairInfo.Rating ?? 0;

        _ragfairServer.Update();

        Assert.That(pmc.RagfairInfo.NotSellSum - notSellSum, Is.EqualTo(10000));
        Assert.That(rating - pmc.RagfairInfo.Rating, Is.EqualTo(0.003).Within(0.0000001));
    }

    [Test]
    public void Update_ExpiredOfferOfMissingProfile_IsDropped()
    {
        var offer = CreateOffer(new MongoId(), _timeUtil.GetTimeStamp() - 10);
        _offerService.AddOffer(offer);

        Assert.DoesNotThrow(() => _ragfairServer.Update());

        Assert.That(_offerHolder.GetOfferById(offer.Id), Is.Null);
    }

    private static double Roubles(PmcData pmc)
    {
        return pmc.Inventory!.Items!.Where(item => item.Template == Money.ROUBLES).Sum(item => item.Upd?.StackObjectsCount ?? 0);
    }

    private List<Message> ReturnedMessages(MongoId sessionId)
    {
        return (_saveServer.GetProfile(sessionId).DialogueRecords ?? [])
            .Values.SelectMany(dialogue => dialogue.Messages ?? [])
            .Where(message => message.TemplateId == GoodsReturnedTemplate)
            .ToList();
    }

    private static RagfairOffer CreateOffer(MongoId ownerId, long endTime, int count = 1)
    {
        var rootItem = new Item
        {
            Id = new MongoId(),
            Template = ItemTpl.BARTER_LEDX_SKIN_TRANSILLUMINATOR,
            ParentId = "hideout",
            SlotId = "hideout",
            Upd = new Upd { StackObjectsCount = count },
        };

        return new RagfairOffer
        {
            Id = new MongoId(),
            CreatedBy = OfferCreator.Player,
            User = new RagfairOfferUser { Id = ownerId, MemberType = MemberCategory.Default },
            Root = rootItem.Id,
            Items = [rootItem],
            Requirements =
            [
                new OfferRequirement
                {
                    TemplateId = Money.ROUBLES,
                    Count = 1000,
                    OnlyFunctional = false,
                },
            ],
            SummaryCost = 1000,
            RequirementsCost = 1000,
            ItemsCost = 2000,
            StartTime = endTime - 3600,
            EndTime = endTime,
            Quantity = count,
        };
    }

    private static async Task<MongoId> CreateUsec()
    {
        var sessionId = new MongoId();
        DI.GetInstance()
            .GetService<SaveServer>()
            .CreateProfile(
                new SPTarkov.Server.Core.Models.Eft.Profile.Info
                {
                    ProfileId = sessionId,
                    ScavengerId = new MongoId(),
                    Aid = 1,
                    Username = sessionId.ToString(),
                    Edition = "Standard",
                }
            );
        await DI.GetInstance()
            .GetService<CreateProfileService>()
            .CreateProfile(
                sessionId,
                new ProfileCreateRequestData
                {
                    Side = "Usec",
                    Nickname = sessionId.ToString()[..15],
                    HeadId = new MongoId("62aca6a1310e67685a2fc2e7"),
                    VoiceId = new MongoId("5fc1223595572123ae7384a3"),
                }
            );

        return sessionId;
    }
}
