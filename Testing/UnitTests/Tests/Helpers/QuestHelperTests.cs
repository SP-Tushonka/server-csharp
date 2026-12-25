using NUnit.Framework;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Helpers.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Eft.Quests;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Routers;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils.Cloners;
using SPTarkov.Server.Core.Utils.Json;

namespace UnitTests.Tests.Helpers;

[TestFixture]
public class QuestHelperTests
{
    private const int GoodTimesLevelRequirement = 27;

    private static readonly MongoId BadRepEvidence = new("5967530a86f77462ba22226b");
    private static readonly MongoId BadRepEvidenceCase = new("5938188786f77474f723e87f");
    private static readonly MongoId SupplyPlans = new("596a0e1686f7741ddf17dbee");
    private static readonly MongoId KindOfSabotage = new("596a101f86f7741ddb481582");
    private static readonly MongoId SupplyPlansCase = new("5938878586f7741b797c562f");
    private static readonly MongoId FogOfWar = new("6a7637fed31fb1191903fc07");
    private static readonly MongoId BlueFireKeep = new("67b892ba0e9aad30720bfc56");
    private static readonly MongoId EvidenceHandOver = new("67bdeeee884b40ea9d08b5c4");
    private static readonly MongoId EvidenceContainer = new("67c033719dacd7c19f0f9f46");
    private static readonly MongoId EvidenceContainerTask = new("692d64d15848ea322008ffd1");
    private static readonly MongoId EvidenceContainerRequested = new("692d6e97fd26fb2545858071");

    private QuestHelper _questHelper = default!;
    private SaveServer _saveServer = default!;

    [SetUp]
    public void Setup()
    {
        _questHelper = DI.GetInstance().GetService<QuestHelper>();
        _saveServer = DI.GetInstance().GetService<SaveServer>();
    }

    [Test]
    public void GetClientQuests_StandardProfile_DoesNotShowEodWhitelistedQuest()
    {
        var sessionId = AddProfileFulfillingGoodTimes(GameEditions.STANDARD);

        var quests = _questHelper.GetClientQuests(sessionId);

        Assert.That(
            quests.Any(q => q.Id == QuestTpl.THE_GOOD_TIMES_PART_1),
            Is.False,
            "Standard profile must not see an EOD-whitelisted quest"
        );
    }

    [Test]
    public void GetClientQuests_EodProfile_ShowsEodWhitelistedQuest()
    {
        var sessionId = AddProfileFulfillingGoodTimes(GameEditions.EDGE_OF_DARKNESS);

        var quests = _questHelper.GetClientQuests(sessionId);

        Assert.That(
            quests.Any(q => q.Id == QuestTpl.THE_GOOD_TIMES_PART_1),
            Is.True,
            "EOD profile should see the whitelisted quest once prerequisites are met"
        );
    }

    [Test]
    public void GetClientQuests_ReturnsCopies_DatabaseQuestUntouched()
    {
        var sessionId = AddProfileFulfillingGoodTimes(GameEditions.STANDARD);

        var quest = _questHelper.GetClientQuests(sessionId).First(q => q.Rewards?.Count > 0);
        var dbQuest = _questHelper.GetQuestsFromDb().First(q => q.Id == quest.Id);
        var dbRewards = dbQuest.Rewards!;
        var dbRewardCount = dbRewards.Count;

        var dbStatus = dbQuest.SptStatus;
        quest.Rewards!.Clear();
        quest.SptStatus = QuestStatusEnum.Fail;

        Assert.That(quest, Is.Not.SameAs(dbQuest));
        Assert.That(quest.Localization, Is.SameAs(dbQuest.Localization));
        Assert.That(dbQuest.Rewards, Is.SameAs(dbRewards));
        Assert.That(dbQuest.Rewards, Has.Count.EqualTo(dbRewardCount));
        Assert.That(dbQuest.SptStatus, Is.EqualTo(dbStatus));
    }

    [Test]
    public void GetClientQuests_CompletedQuestOfEndedEvent_IsHidden()
    {
        var sessionId = AddProfileFulfillingGoodTimes(GameEditions.STANDARD);
        _saveServer
            .GetProfile(sessionId)
            .CharacterData!.PmcData!.Quests!.Add(
                new QuestStatus
                {
                    QId = FogOfWar,
                    StartTime = 0,
                    Status = QuestStatusEnum.Success,
                    StatusTimers = new Dictionary<QuestStatusEnum, double> { { QuestStatusEnum.Success, 0 } },
                }
            );

        var quests = _questHelper.GetClientQuests(sessionId);

        Assert.That(quests.Any(q => q.Id == FogOfWar), Is.False);
        Assert.That(quests.Any(q => q.Id == QuestTpl.SHOOTING_CANS), Is.True);
    }

    [TestCase(false, true)]
    [TestCase(null, false)]
    public void GetClientQuests_StartedStoryTask_HiddenWithoutTutorialFlag(bool? tutorialCompleted, bool expected)
    {
        var sessionId = AddProfileFulfillingGoodTimes(GameEditions.STANDARD);
        var profile = _saveServer.GetProfile(sessionId);
        profile.SptData = DI.GetInstance().GetService<ProfileHelper>().GetDefaultSptDataObject();
        profile.SptData.TutorialCompleted = tutorialCompleted;
        profile.CharacterData!.PmcData!.Quests!.Add(
            new QuestStatus
            {
                QId = BlueFireKeep,
                StartTime = 0,
                Status = QuestStatusEnum.Started,
                StatusTimers = new Dictionary<QuestStatusEnum, double> { { QuestStatusEnum.Started, 0 } },
            }
        );

        var quests = _questHelper.GetClientQuests(sessionId);

        Assert.That(quests.Any(q => q.Id == BlueFireKeep), Is.EqualTo(expected));
        Assert.That(quests.Any(q => q.Id == QuestTpl.SHOOTING_CANS), Is.True);
    }

    [TestCase(0.1, false)]
    [TestCase(0.2, true)]
    public void TraderStandingRequirementCheck_FractionalRequirement_ComparesUnrounded(double standing, bool expected)
    {
        var condition = new QuestCondition
        {
            Id = new MongoId(),
            DynamicLocale = false,
            ConditionType = "TraderStanding",
            Target = new ListOrT<string>(null, Traders.PRAPOR.ToString()),
            Value = 0.2,
            CompareMethod = ">=",
        };
        var pmc = new PmcData
        {
            TradersInfo = new Dictionary<MongoId, TraderInfo>
            {
                {
                    Traders.PRAPOR,
                    new TraderInfo { Standing = standing }
                },
            },
        };

        Assert.That(
            DI.GetInstance().GetService<QuestAvailabilityHelper>().TraderStandingRequirementCheck(condition, pmc),
            Is.EqualTo(expected)
        );
    }

    [TestCase(null, true)]
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void FailQuest_QuestItemOnlyItNeeds_RemovedUnlessTheRequestKeepsIt(bool? removeExcessItems, bool removed)
    {
        var pmc = AddProfileWithQuestItem(BadRepEvidenceCase, BadRepEvidence);
        var sessionId = pmc.SessionId!.Value;
        var caseId = pmc.Inventory!.Items!.Single(item => item.Template == BadRepEvidenceCase).Id;
        var output = DI.GetInstance().GetService<EventOutputHolder>().GetOutput(sessionId);

        _questHelper.FailQuest(
            pmc,
            new FailQuestRequestData { QuestId = BadRepEvidence, RemoveExcessItems = removeExcessItems },
            sessionId,
            output
        );

        Assert.That(pmc.Inventory.Items.Any(item => item.Id == caseId), Is.EqualTo(!removed));
        Assert.That(output.ProfileChanges[sessionId].Items.DeletedItems.Any(item => item.Id == caseId), Is.EqualTo(removed));
    }

    [Test]
    public void FailQuest_QuestItemAnotherRunningQuestNeeds_IsKept()
    {
        var pmc = AddProfileWithQuestItem(SupplyPlansCase, SupplyPlans, KindOfSabotage);
        var sessionId = pmc.SessionId!.Value;

        _questHelper.FailQuest(
            pmc,
            new FailQuestRequestData { QuestId = KindOfSabotage },
            sessionId,
            DI.GetInstance().GetService<EventOutputHolder>().GetOutput(sessionId)
        );

        Assert.That(pmc.Inventory!.Items!.Any(item => item.Template == SupplyPlansCase), Is.True);
    }

    [Test]
    public void FailQuest_EvidenceContainerAskedForAgain_MailsOneAndRestartsTheTask()
    {
        var pmc = AddProfileWithQuestItem(EvidenceContainer, EvidenceContainerTask, EvidenceHandOver);
        var sessionId = pmc.SessionId!.Value;
        pmc.Quests!.Single(quest => quest.QId == EvidenceHandOver).Status = QuestStatusEnum.Success;
        pmc.Variables = new Dictionary<MongoId, int> { { EvidenceContainerRequested, 1 } };

        _questHelper.FailQuest(
            pmc,
            new FailQuestRequestData { QuestId = EvidenceContainerTask },
            sessionId,
            DI.GetInstance().GetService<EventOutputHolder>().GetOutput(sessionId)
        );
        _questHelper.GetClientQuests(sessionId);

        var mailed = _saveServer
            .GetProfile(sessionId)
            .DialogueRecords!.Values.SelectMany(dialogue => dialogue.Messages!)
            .SelectMany(message => message.Items?.Data ?? []);
        Assert.That(mailed.Count(item => item.Template == EvidenceContainer), Is.EqualTo(1), "mailed");
        Assert.That(pmc.Inventory!.Items!.Any(item => item.Template == EvidenceContainer), Is.False, "old one");
        Assert.That(pmc.Quests!.Single(quest => quest.QId == EvidenceContainerTask).Status, Is.EqualTo(QuestStatusEnum.Started));
    }

    [TestCase(QuestStatusEnum.Started, QuestStatusEnum.Fail)]
    [TestCase(QuestStatusEnum.Success, QuestStatusEnum.Success)]
    public void CompleteQuest_OtherQuestFailsOnIt_FailsUnlessFinished(QuestStatusEnum before, QuestStatusEnum after)
    {
        var pmc = AddProfileWithQuestItem(SupplyPlansCase, SupplyPlans, KindOfSabotage);
        var sessionId = pmc.SessionId!.Value;
        DI.GetInstance().GetService<TraderHelper>().ResetTrader(sessionId, Traders.SKIER);
        var supplyPlans = pmc.Quests!.Single(quest => quest.QId == SupplyPlans);
        supplyPlans.Status = before;

        _questHelper.CompleteQuest(pmc, new CompleteQuestRequestData { QuestId = KindOfSabotage }, sessionId);

        Assert.That(supplyPlans.Status, Is.EqualTo(after));
    }

    [Test]
    public void HandoverQuest_ItemNoLongerInProfile_ReturnsAnError()
    {
        var pmc = AddProfileWithQuestItem(SupplyPlansCase, SupplyPlans);
        var conditions = _questHelper.GetQuestFromDb(SupplyPlans, pmc)!.Conditions.AvailableForFinish!;

        var output = DI.GetInstance()
            .GetService<QuestController>()
            .HandoverQuest(
                pmc,
                new HandoverQuestRequestData
                {
                    QuestId = SupplyPlans,
                    ConditionId = conditions.First(condition => condition.ConditionType == "HandoverItem").Id,
                    Items = [new() { Id = new MongoId(), Count = 1 }],
                },
                pmc.SessionId!.Value
            );

        Assert.That(output.Warnings, Has.Count.EqualTo(1));
    }

    [TestCase("68f4d98bd2016ca1a60461a4", QuestStatusEnum.Started, "6903cc5963aaab6fac021c3e")]
    [TestCase("68f4d98bd2016ca1a60461a4", QuestStatusEnum.Success, "6903cc66fe75ce0c990014b0")]
    [TestCase("67bc8c817801bf5c41017b73", QuestStatusEnum.Fail, "68e4ede761ed7c6558080a4f")]
    public void ApplyQuestReward_QuestHasNoteForItsState_AddsItOnceAsUnread(string questId, QuestStatusEnum state, string noteId)
    {
        var pmc = AddProfileWithQuestItem(SupplyPlansCase, SupplyPlans);
        var sessionId = pmc.SessionId!.Value;
        var output = DI.GetInstance().GetService<EventOutputHolder>().GetOutput(sessionId);
        var questRewardHelper = DI.GetInstance().GetService<QuestRewardHelper>();

        questRewardHelper.ApplyQuestReward(pmc, new MongoId(questId), state, sessionId, output);
        questRewardHelper.ApplyQuestReward(pmc, new MongoId(questId), state, sessionId, output);

        MongoId[] expected = [new(noteId)];
        Assert.That(output.ProfileChanges![sessionId].NewQuestNotes, Is.EqualTo(expected));
        Assert.That(pmc.QuestNotes![new MongoId(noteId)], Is.False);
    }

    private PmcData AddProfileWithQuestItem(MongoId questItemTpl, params MongoId[] startedQuests)
    {
        var profileHelper = DI.GetInstance().GetService<ProfileHelper>();
        var template = DI.GetInstance().GetService<ICloner>().Clone(profileHelper.GetProfileTemplateForSide("Standard", "Usec"))!;
        var sessionId = new MongoId();
        var pmc = template.Character!;
        pmc.Id = sessionId;
        pmc.SessionId = sessionId;
        pmc.RepeatableQuests = [];
        pmc.Quests = startedQuests
            .Select(questId => new QuestStatus
            {
                QId = questId,
                StartTime = 0,
                Status = QuestStatusEnum.Started,
                StatusTimers = new Dictionary<QuestStatusEnum, double> { { QuestStatusEnum.Started, 0 } },
            })
            .ToList();
        pmc.Inventory!.Items!.Add(
            new Item
            {
                Id = new MongoId(),
                Template = questItemTpl,
                ParentId = pmc.Inventory.QuestStashItems.ToString(),
                SlotId = "hideout",
            }
        );

        _saveServer.AddProfile(
            new SptProfile
            {
                ProfileInfo = new SPTarkov.Server.Core.Models.Eft.Profile.Info { ProfileId = sessionId, Edition = "Standard" },
                CharacterData = new Characters { PmcData = pmc, ScavData = new PmcData() },
                DialogueRecords = template.Dialogues ?? [],
                UserBuildData = template.UserBuilds,
                SptData = profileHelper.GetDefaultSptDataObject(),
                InsuranceList = [],
                TraderPurchases = [],
            }
        );

        return pmc;
    }

    [Test]
    public void AcceptQuest_QuestWithATimerOnTheAcceptedOne_StartsOnTheFirstAccept()
    {
        var sessionId = AddProfileFulfillingGoodTimes(GameEditions.STANDARD);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Bonuses = [];
        var controller = DI.GetInstance().GetService<QuestController>();

        var opened = controller
            .AcceptQuest(pmc, new AcceptQuestRequestData { QuestId = QuestTpl.A_HELPING_HAND }, sessionId)
            .ProfileChanges[sessionId]
            .Quests!.Select(quest => quest.Id)
            .ToList();
        var waiting = pmc.Quests!.Single(quest => quest.QId == QuestTpl.SHIPPING_DELAY_PART_2).Status;
        controller.AcceptQuest(pmc, new AcceptQuestRequestData { QuestId = QuestTpl.SHIPPING_DELAY_PART_2 }, sessionId);

        Assert.That(opened, Does.Not.Contain(QuestTpl.SHIPPING_DELAY_PART_2));
        Assert.That(waiting, Is.EqualTo(QuestStatusEnum.AvailableAfter));
        Assert.That(pmc.Quests!.Single(quest => quest.QId == QuestTpl.SHIPPING_DELAY_PART_2).Status, Is.EqualTo(QuestStatusEnum.Started));
    }

    [Test]
    public void GetClientQuests_QuestItOpenedWithIsDone_KeepsAnOpenQuestOnOffer([Values] bool alreadyOpen)
    {
        var sessionId = AddProfileFulfillingGoodTimes(GameEditions.STANDARD);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.TradersInfo![Traders.BTR] = new TraderInfo
        {
            LoyaltyLevel = 1,
            Standing = 0,
            Unlocked = true,
        };
        AddQuest(QuestTpl.A_HELPING_HAND, QuestStatusEnum.Success);
        if (alreadyOpen)
        {
            AddQuest(QuestTpl.SHIPPING_DELAY_PART_2, QuestStatusEnum.AvailableForStart);
        }

        var quests = _questHelper.GetClientQuests(sessionId);

        Assert.That(quests.Any(quest => quest.Id == QuestTpl.SHIPPING_DELAY_PART_2), Is.EqualTo(alreadyOpen));

        void AddQuest(MongoId questId, QuestStatusEnum status)
        {
            pmc.Quests!.Add(
                new QuestStatus
                {
                    QId = questId,
                    StartTime = 0,
                    Status = status,
                    StatusTimers = new Dictionary<QuestStatusEnum, double> { { status, 0 } },
                }
            );
        }
    }

    private MongoId AddProfileFulfillingGoodTimes(string gameVersion)
    {
        var sessionId = new MongoId();

        var pmc = new PmcData
        {
            Info = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Info
            {
                Side = "Usec",
                Level = GoodTimesLevelRequirement,
                GameVersion = gameVersion,
            },
            Quests =
            [
                new QuestStatus
                {
                    QId = QuestTpl.SHOOTING_CANS,
                    StartTime = 0,
                    Status = QuestStatusEnum.Success,
                    StatusTimers = new Dictionary<QuestStatusEnum, double> { { QuestStatusEnum.Success, 0 } },
                },
            ],

            TradersInfo = new[] { Traders.PRAPOR, Traders.MECHANIC, Traders.THERAPIST, Traders.SKIER, Traders.RAGMAN }.ToDictionary(
                trader => trader,
                _ => new TraderInfo
                {
                    LoyaltyLevel = 4,
                    Standing = 999,
                    Unlocked = true,
                }
            ),
        };

        var profile = new SptProfile
        {
            ProfileInfo = new SPTarkov.Server.Core.Models.Eft.Profile.Info { ProfileId = sessionId },
            CharacterData = new Characters { PmcData = pmc },
        };

        _saveServer.AddProfile(profile);

        return sessionId;
    }
}
