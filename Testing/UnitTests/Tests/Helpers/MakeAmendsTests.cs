using NUnit.Framework;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Eft.Quests;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Servers;

namespace UnitTests.Tests.Helpers;

[TestFixture]
public class MakeAmendsTests
{
    private QuestHelper _questHelper = default!;
    private SaveServer _saveServer = default!;

    [SetUp]
    public void Setup()
    {
        _questHelper = DI.GetInstance().GetService<QuestHelper>();
        _saveServer = DI.GetInstance().GetService<SaveServer>();
    }

    [TestCase(QuestStatusEnum.Success)]
    [TestCase(QuestStatusEnum.Fail)]
    public void GetClientQuests_LightkeeperLost_OffersBuyout(QuestStatusEnum acquaintedStatus)
    {
        var sessionId = AddProfile(acquaintedStatus, 0);

        Assert.That(GetListedStatus(sessionId, QuestTpl.MAKE_AMENDS_BUYOUT), Is.EqualTo(QuestStatusEnum.AvailableForStart));
    }

    [TestCase(QuestStatusEnum.Success, 0.01)]
    [TestCase(QuestStatusEnum.Started, 0)]
    public void GetClientQuests_LightkeeperNotLost_HidesBuyout(QuestStatusEnum acquaintedStatus, double standing)
    {
        var sessionId = AddProfile(acquaintedStatus, standing);

        Assert.That(GetListedStatus(sessionId, QuestTpl.MAKE_AMENDS_BUYOUT), Is.Null);
    }

    [Test]
    public void GetClientQuests_StandingRisesAfterLosingLightkeeper_KeepsBuyoutOnOffer()
    {
        var sessionId = AddProfile(QuestStatusEnum.Success, 0.02);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Quests!.Add(CreateQuest(QuestTpl.MAKE_AMENDS_BUYOUT, QuestStatusEnum.AvailableForStart));

        Assert.That(GetListedStatus(sessionId, QuestTpl.MAKE_AMENDS_BUYOUT), Is.EqualTo(QuestStatusEnum.AvailableForStart));
    }

    [Test]
    public void CompleteQuest_Buyout_OffersEquipmentAndSetsNoVariables()
    {
        var sessionId = AddProfile(QuestStatusEnum.Success, 0);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Quests!.Add(CreateQuest(QuestTpl.MAKE_AMENDS_BUYOUT, QuestStatusEnum.AvailableForFinish));

        _questHelper.CompleteQuest(
            pmc,
            new CompleteQuestRequestData { QuestId = QuestTpl.MAKE_AMENDS_BUYOUT, RemoveExcessItems = false },
            sessionId
        );

        Assert.That(pmc.TradersInfo![Traders.LIGHTHOUSEKEEPER].Standing, Is.EqualTo(0.01));
        Assert.That(pmc.Variables, Is.Empty);
        Assert.That(GetListedStatus(sessionId, QuestTpl.MAKE_AMENDS_EQUIPMENT), Is.EqualTo(QuestStatusEnum.AvailableForStart));
    }

    private QuestStatusEnum? GetListedStatus(MongoId sessionId, MongoId questId)
    {
        return _questHelper.GetClientQuests(sessionId).Find(quest => quest.Id == questId)?.SptStatus;
    }

    private MongoId AddProfile(QuestStatusEnum acquaintedStatus, double standing)
    {
        var sessionId = new MongoId();
        _saveServer.AddProfile(
            new SptProfile
            {
                ProfileInfo = new SPTarkov.Server.Core.Models.Eft.Profile.Info { ProfileId = sessionId, Edition = "Standard" },
                CharacterData = new Characters
                {
                    PmcData = new PmcData
                    {
                        Id = sessionId,
                        Info = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Info
                        {
                            Side = "Usec",
                            Level = 45,
                            GameVersion = GameEditions.STANDARD,
                        },
                        Inventory = new BotBaseInventory { Items = [] },
                        Quests = [CreateQuest(QuestTpl.TO_THE_LIGHT_GETTING_ACQUAINTED, acquaintedStatus)],
                        RepeatableQuests = [],
                        Bonuses = [],
                        Achievements = [],
                        Variables = [],
                        TradersInfo = new Dictionary<MongoId, TraderInfo>
                        {
                            [Traders.LIGHTHOUSEKEEPER] = new() { LoyaltyLevel = 1, Standing = standing },
                            [Traders.MECHANIC] = new() { LoyaltyLevel = 1, Unlocked = true },
                        },
                    },
                },
                SptData = new Spt(),
            }
        );

        return sessionId;
    }

    private static QuestStatus CreateQuest(MongoId questId, QuestStatusEnum status)
    {
        return new QuestStatus
        {
            QId = questId,
            StartTime = 0,
            Status = status,
            StatusTimers = new Dictionary<QuestStatusEnum, double> { [status] = 0 },
        };
    }
}
