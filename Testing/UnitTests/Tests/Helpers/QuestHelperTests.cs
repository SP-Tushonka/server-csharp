using NUnit.Framework;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils.Json;

namespace UnitTests.Tests.Helpers;

[TestFixture]
public class QuestHelperTests
{
    private const int GoodTimesLevelRequirement = 27;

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
