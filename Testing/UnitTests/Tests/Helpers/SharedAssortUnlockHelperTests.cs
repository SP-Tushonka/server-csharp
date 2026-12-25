using NUnit.Framework;
using SPTarkov.Server.Core.Helpers.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Servers;

namespace UnitTests.Tests.Helpers;

[TestFixture]
public class SharedAssortUnlockHelperTests
{
    private static readonly MongoId SignalPart3 = new("5ac346cf86f7741d63233a02");
    private static readonly MongoId IllWisher = new("5ac3467986f7741d6224abc2");
    private static readonly MongoId SignalJammerOffer = new("6b09ba04deec90b71400a049");

    private SharedAssortUnlockHelper _sharedAssortUnlockHelper = default!;
    private TraderAssortHelper _traderAssortHelper = default!;
    private SaveServer _saveServer = default!;

    [SetUp]
    public void Setup()
    {
        _sharedAssortUnlockHelper = DI.GetInstance().GetService<SharedAssortUnlockHelper>();
        _traderAssortHelper = DI.GetInstance().GetService<TraderAssortHelper>();
        _saveServer = DI.GetInstance().GetService<SaveServer>();
    }

    [Test]
    public void GetSharingQuests_QuestRewardingSameOffer_IsFound()
    {
        Assert.That(_sharedAssortUnlockHelper.GetSharingQuests(IllWisher), Does.Contain(SignalPart3));
    }

    [Test]
    public void GetAssort_SharingQuestStarted_ShowsOfferLinkedToOtherQuest()
    {
        var sessionId = AddProfile(SignalPart3, QuestStatusEnum.Started);

        var assort = _traderAssortHelper.GetAssort(sessionId, Traders.MECHANIC);

        Assert.That(assort.Items.Select(item => item.Id), Does.Contain(SignalJammerOffer));
    }

    [Test]
    public void GetAssort_NoUnlockingQuestStarted_HidesOffer()
    {
        var sessionId = AddProfile(IllWisher, QuestStatusEnum.AvailableForStart);

        var assort = _traderAssortHelper.GetAssort(sessionId, Traders.MECHANIC);

        Assert.That(assort.Items.Select(item => item.Id), Does.Not.Contain(SignalJammerOffer));
    }

    private MongoId AddProfile(MongoId questId, QuestStatusEnum status)
    {
        var sessionId = new MongoId();
        _saveServer.AddProfile(
            new SptProfile
            {
                ProfileInfo = new SPTarkov.Server.Core.Models.Eft.Profile.Info { ProfileId = sessionId },
                CharacterData = new Characters
                {
                    PmcData = new PmcData
                    {
                        Info = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Info { Side = "Usec", Level = 20 },
                        Quests =
                        [
                            new QuestStatus
                            {
                                QId = questId,
                                StartTime = 0,
                                Status = status,
                                StatusTimers = [],
                            },
                        ],
                        TradersInfo = new Dictionary<MongoId, TraderInfo>
                        {
                            {
                                Traders.MECHANIC,
                                new TraderInfo { LoyaltyLevel = 1, Unlocked = true }
                            },
                        },
                    },
                },
                SptData = new Spt(),
            }
        );

        return sessionId;
    }
}
