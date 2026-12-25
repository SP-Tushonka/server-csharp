using System.Text.Json.Nodes;
using NUnit.Framework;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Migration;
using SPTarkov.Server.Core.Migration.Migrations._5._0;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;
using CharacterInfo = SPTarkov.Server.Core.Models.Eft.Common.Tables.Info;

namespace UnitTests.Tests.Migration;

[TestFixture]
public class ProfileRepairMigrationTests
{
    private const string BlueFireKeep = "67b892ba0e9aad30720bfc56";
    private const string BlueFireSell = "67b892b832f50fb7ec084426";
    private const string TheyAreAlreadyHere = "6903d779fdfc4078740a4bd0";
    private const string TheyAreAlreadyHereStartVariable = "690941b7e110c6855b7427ff";
    private const string SkyfallCase = "67bde59edb4b617a6c0d69f8";
    private const string SkyfallCaseHandOver = "679cdee4ce3a208fee0ad657";
    private const string LabyrinthResearchNote = "68d2fdbbf8817df4690db3d5";
    private const string LabyrinthResearchNoteTask = "68e3a3e51edf1ca810009a99";
    private const string EvidenceContainer = "67c033719dacd7c19f0f9f46";
    private const string EvidenceContainerTask = "692d64d15848ea322008ffd1";
    private const string SaviorLastMission = "67bdf8c066ca1d79a202463a";
    private const string EvidenceHandOver = "67bdeeee884b40ea9d08b5c4";
    private const string LastMissionFinishedStep = "692d6e251f203308915f0d97";
    private const string QuestStash = "5fe4977574f15b4ad31b66b8";
    private const string AShooterBornInHeaven = "5c0bde0986f77479cf22c2f8";
    private const string ChemicalPart4 = "597a0f5686f774273b74f676";
    private const string QuestAddedIn1X = "68ee1c18b4e5bc9a68018cd7";
    private const string HealthCarePrivacy = "5a68661a86f774500f48afb0";
    private const string Colleagues = "5edab736cc183c769d778bc2";
    private const string ColleaguesFlag = "6a4e3d7f6924652dbfcc73e7";
    private const string AllIsRevealed = "669fa39ee749756c920d02c8";
    private const string AllIsRevealedFlag = "6a4e3d161eda9109d96a17d9";
    private const string PopulationCensusFlag = "6a4e3d3047471da054435437";
    private const string GloryToCpsuRewardFlag = "6a268897701df7f8a201d613";
    private const string DialogueFlag = "69169afcfeab301abf23af6e";

    [Test]
    public void RemoveDuplicateQuests_RepeatedEntry_KeepsTheFirst()
    {
        var migration = new RemoveDuplicateQuests();
        var profile = Profile(Quest(BlueFireKeep, 4), Quest(BlueFireKeep, 2), Quest(BlueFireSell, 5));

        Assert.That(CanMigrate(migration, profile), Is.True);
        migration.Migrate(profile);

        var quests = profile["characters"]!["pmc"]!["Quests"]!.AsArray();
        Assert.That(quests.Select(quest => quest!["qid"]!.GetValue<string>()), Is.EqualTo(new[] { BlueFireKeep, BlueFireSell }));
        Assert.That(quests[0]!["status"]!.GetValue<int>(), Is.EqualTo(4));
        Assert.That(CanMigrate(migration, profile), Is.False);
    }

    [TestCase(4, true)]
    [TestCase(2, false)]
    public void RestoreTutorialObjective_TutorialQuestWithoutItsObjective_RecordsItOnlyWhenCompleted(int status, bool expected)
    {
        var tutorialQuest = DI.GetInstance().GetService<GlobalTable>().Configuration.Tutorial.TutorAutoStartQuestId;
        var objectives = DI.GetInstance()
            .GetService<TemplateTable>()
            .Quests[new MongoId(tutorialQuest)]
            .Conditions.AvailableForFinish.Select(condition => condition.Id.ToString());
        var migration = new RestoreTutorialObjective(
            DI.GetInstance().GetService<GlobalTable>(),
            DI.GetInstance().GetService<TemplateTable>()
        );
        var profile = Profile(Quest(tutorialQuest, status));

        Assert.That(CanMigrate(migration, profile), Is.EqualTo(expected));
        if (!expected)
        {
            return;
        }

        migration.Migrate(profile);

        var completed = profile["characters"]!["pmc"]!["Quests"]![0]!["completedConditions"]!.AsArray();
        Assert.That(completed.Select(condition => condition!.GetValue<string>()), Is.EqualTo(objectives));
        Assert.That(CanMigrate(migration, profile), Is.False);
    }

    [TestCase(2, true)]
    [TestCase(4, true)]
    [TestCase(5, false)]
    [TestCase(9, false)]
    public void AddMissingStartVariables_StartVariableMissing_SetsItOnlyForQuestsThatRan(int status, bool expected)
    {
        var migration = new AddMissingStartVariables(DI.GetInstance().GetService<TemplateTable>());
        var profile = Profile(Quest(TheyAreAlreadyHere, status));

        Assert.That(CanMigrate(migration, profile), Is.EqualTo(expected));
        if (!expected)
        {
            return;
        }

        migration.Migrate(profile);

        Assert.That(profile["characters"]!["pmc"]!["Variables"]![TheyAreAlreadyHereStartVariable]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(CanMigrate(migration, profile), Is.False);
    }

    [TestCase(2, true)]
    [TestCase(5, false)]
    public void RepairStoryChapters_AlternativeLeftRunning_IsPickedUp(int sellStatus, bool expected)
    {
        var migration = DI.GetInstance().GetService<RepairStoryChapters>();

        Assert.That(CanMigrate(migration, Profile(Quest(BlueFireKeep, 4), Quest(BlueFireSell, sellStatus))), Is.EqualTo(expected));
    }

    [TestCase(2, true, 2)]
    [TestCase(2, false, 4)]
    [TestCase(4, true, 4)]
    public void RepairStoryChapters_EvidenceContainerTaskFinished_ReopensItWhileTheLastMissionRuns(
        int lastMissionStatus,
        bool lastMissionCounted,
        int expectedStatus
    )
    {
        var migration = DI.GetInstance().GetService<RepairStoryChapters>();
        var containerTask = Quest(EvidenceContainerTask, 4);
        containerTask["completedConditions"] = lastMissionCounted ? new JsonArray(LastMissionFinishedStep) : [];
        var profile = Profile(Quest(EvidenceHandOver, 4), containerTask, Quest(SaviorLastMission, lastMissionStatus));

        Assert.That(CanMigrate(migration, profile), Is.EqualTo(expectedStatus == 2));

        var pmc = DI.GetInstance().GetService<JsonUtil>().Deserialize<PmcData>(profile["characters"]!["pmc"]!.ToJsonString())!;
        migration.Repair(pmc);

        Assert.That(pmc.GetQuestStatus(new MongoId(EvidenceContainerTask)), Is.EqualTo((QuestStatusEnum)expectedStatus));
    }

    [TestCase(4, true)]
    [TestCase(2, false)]
    public void UnlockQuestLocations_HangoverFinished_UnlocksIcebreaker(int status, bool expected)
    {
        var migration = new UnlockQuestLocations(DI.GetInstance().GetService<QuestConfig>(), DI.GetInstance().GetService<JsonUtil>());
        var profile = Profile(Quest("69c2a2d004de49c8f0055a3d", status));

        Assert.That(CanMigrate(migration, profile), Is.EqualTo(expected));
        if (!expected)
        {
            return;
        }

        migration.Migrate(profile);

        Assert.That(
            profile["characters"]!["pmc"]!["UnlockedLocations"]!.AsArray().Select(location => location!.GetValue<string>()),
            Is.EqualTo(new[] { "Icebreaker" })
        );
        Assert.That(CanMigrate(migration, profile), Is.False);
    }

    [TestCase(2, 2)]
    [TestCase(4, 4)]
    [TestCase(1, null)]
    public void AddProfileOnlyQuests_UnheardDocumentsTaskReached_AddsTheirGate(int taskStatus, int? expectedGateStatus)
    {
        var migration = new AddProfileOnlyQuests(
            DI.GetInstance().GetService<QuestConfig>(),
            DI.GetInstance().GetService<JsonUtil>(),
            DI.GetInstance().GetService<TimeUtil>()
        );
        var profile = Profile(Quest("67ced01df816f16d9a00d586", taskStatus));

        Assert.That(CanMigrate(migration, profile), Is.EqualTo(expectedGateStatus is not null));
        if (expectedGateStatus is null)
        {
            return;
        }

        migration.Migrate(profile);

        var gate = profile["characters"]!["pmc"]!["Quests"]!
            .AsArray()
            .Single(quest => quest!["qid"]!.GetValue<string>() == "694a6c7b2ff4f21af6040103");
        Assert.That(gate!["status"]!.GetValue<int>(), Is.EqualTo(expectedGateStatus));
        Assert.That(CanMigrate(migration, profile), Is.False);
    }

    [TestCase("67499b9b909d2013670a5029", true)]
    [TestCase("5449016a4bdc2d6f028b456f", false)]
    public void MoveQuestItemsToQuestStash_ItemInMainStash_IsPickedUpWhenItBelongsInTheQuestStash(string template, bool expected)
    {
        var migration = DI.GetInstance().GetService<MoveQuestItemsToQuestStash>();
        var profile = Profile();
        profile["characters"]!["pmc"]!["Inventory"] = new JsonObject
        {
            ["stash"] = "5fe4977574f15b4ad31b66b6",
            ["questStashItems"] = "5fe4977574f15b4ad31b66b8",
            ["items"] = new JsonArray(
                new JsonObject { ["_id"] = "5fe4977574f15b4ad31b66b6", ["_tpl"] = "5811ce772459770e9e5f9532" },
                new JsonObject
                {
                    ["_id"] = "676db384777490e23c45b657",
                    ["_tpl"] = template,
                    ["parentId"] = "5fe4977574f15b4ad31b66b6",
                    ["slotId"] = "hideout",
                }
            ),
        };

        Assert.That(CanMigrate(migration, profile), Is.EqualTo(expected));
    }

    [TestCase(SkyfallCase, SkyfallCaseHandOver, 5, true)]
    [TestCase(SkyfallCase, SkyfallCaseHandOver, 2, false)]
    [TestCase(LabyrinthResearchNote, LabyrinthResearchNoteTask, 5, false)]
    public void RemoveFailedQuestItems_ItemInQuestStash_IsRemovedWhenOnlyAFailedQuestAskedForIt(
        string template,
        string questId,
        int status,
        bool expected
    )
    {
        var migration = DI.GetInstance().GetService<RemoveFailedQuestItems>();
        var profile = Profile(Quest(questId, status));
        profile["characters"]!["pmc"]!["Inventory"] = new JsonObject
        {
            ["questStashItems"] = QuestStash,
            ["items"] = new JsonArray(
                new JsonObject
                {
                    ["_id"] = "676db384777490e23c45b657",
                    ["_tpl"] = template,
                    ["parentId"] = QuestStash,
                    ["slotId"] = "hideout",
                }
            ),
        };

        Assert.That(CanMigrate(migration, profile), Is.EqualTo(expected));
        if (!expected)
        {
            return;
        }

        var pmc = DI.GetInstance().GetService<JsonUtil>().Deserialize<PmcData>(profile["characters"]!["pmc"]!.ToJsonString())!;
        pmc.InsuredItems = [];
        migration.PostMigrate(new SptProfile { CharacterData = new Characters { PmcData = pmc } });

        Assert.That(pmc.Inventory!.Items, Is.Empty);
    }

    [TestCase(EvidenceHandOver, 4, false)]
    [TestCase(EvidenceHandOver, 5, true)]
    [TestCase(SaviorLastMission, 2, false)]
    public void RemoveFailedQuestItems_EvidenceContainer_IsKeptWhileThePlayerNeedsIt(string questId, int status, bool removed)
    {
        var migration = DI.GetInstance().GetService<RemoveFailedQuestItems>();
        var profile = Profile(Quest(EvidenceContainerTask, 5), Quest(questId, status));
        profile["characters"]!["pmc"]!["Inventory"] = new JsonObject
        {
            ["questStashItems"] = QuestStash,
            ["items"] = new JsonArray(
                new JsonObject
                {
                    ["_id"] = "676db384777490e23c45b657",
                    ["_tpl"] = EvidenceContainer,
                    ["parentId"] = QuestStash,
                    ["slotId"] = "hideout",
                }
            ),
        };

        Assert.That(CanMigrate(migration, profile), Is.EqualTo(removed));
    }

    [TestCase(true, null, true)]
    [TestCase(true, true, false)]
    [TestCase(false, null, false)]
    public void AddMissingTutorialFlag_FlagMissing_IsAddedOnlyToProfilesMadeBy50(
        bool hasStorylineTrader,
        bool? tutorialCompleted,
        bool expected
    )
    {
        var migration = new AddMissingTutorialFlag();
        var profile = Profile();
        profile["characters"]!["pmc"]!["TradersInfo"] = hasStorylineTrader
            ? new JsonObject { [Traders.STORYLINE.ToString()] = new JsonObject() }
            : new JsonObject();
        profile["spt"] = new JsonObject { ["version"] = "5.0.0 (Migrated from 3.11)", ["tutorialCompleted"] = tutorialCompleted };

        Assert.That(CanMigrate(migration, profile), Is.EqualTo(expected));
        if (!expected)
        {
            return;
        }

        migration.Migrate(profile);

        Assert.That(profile["spt"]!["tutorialCompleted"]!.GetValue<bool>(), Is.False);
        Assert.That(CanMigrate(migration, profile), Is.False);
    }

    [Test]
    public void AddMissingProfileFields_ProfileFromBefore10_GetsTheNewFieldsAndKeepsItsOwn()
    {
        var migration = new AddMissingProfileFields();
        var profile = Profile();
        profile["characters"]!["pmc"]!["Info"] = new JsonObject { ["PrestigeLevel"] = 2 };
        profile["characters"]!["pmc"]!["Hideout"] = new JsonObject();

        Assert.That(CanMigrate(migration, profile), Is.True);
        migration.Migrate(profile);

        var pmc = profile["characters"]!["pmc"]!;
        Assert.That(pmc["Ending"]!["current"]!.GetValue<string>(), Is.Empty);
        Assert.That(pmc["UnlockedLocations"]!.AsArray(), Is.Empty);
        Assert.That(pmc["Hideout"]!["MannequinPoses"], Is.Not.Null);
        Assert.That(pmc["Info"]!["PrestigeLevel"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(CanMigrate(migration, profile), Is.False);
    }

    [TestCase(false, null, false, true)]
    [TestCase(true, null, false, false)]
    [TestCase(false, false, false, false)]
    [TestCase(false, null, true, false)]
    public void ConvertLegacyProgress_RunsOnceOnProfilesFromBefore10(
        bool hasStorylineTrader,
        bool? tutorialCompleted,
        bool converted,
        bool expected
    )
    {
        var migration = DI.GetInstance().GetService<ConvertLegacyProgress>();
        var profile = Profile();
        profile["characters"]!["pmc"]!["TradersInfo"] = hasStorylineTrader
            ? new JsonObject { [Traders.STORYLINE.ToString()] = new JsonObject() }
            : new JsonObject { [Traders.PRAPOR.ToString()] = new JsonObject() };
        profile["spt"] = new JsonObject
        {
            ["tutorialCompleted"] = tutorialCompleted,
            ["migrations"] = converted ? new JsonObject { [migration.MigrationName] = 1 } : new JsonObject(),
        };

        Assert.That(CanMigrate(migration, profile), Is.EqualTo(expected));
    }

    // 0.16 needs 7,280,825 experience for level 55 and 472,435 more for 56, 1.x needs 12,874,041 and 893,877 more
    [TestCase(7_280_825 + 94_487, 12_874_041 + 178_775, 55)]
    [TestCase(7_280_825, 12_874_041, 55)]
    [TestCase(500, 500, 1)]
    public void ConvertLegacyProgress_Experience_KeepsTheLevelAndTheProgressIntoIt(
        int legacyExperience,
        int expectedExperience,
        int expectedLevel
    )
    {
        var migration = DI.GetInstance().GetService<ConvertLegacyProgress>();
        var expTable = DI.GetInstance().GetService<GlobalTable>().Configuration.Exp.Level.ExperienceTable;
        var pmc = new PmcData { Info = new CharacterInfo { Experience = legacyExperience } };

        migration.ConvertExperience(pmc);

        Assert.That(pmc.Info.Experience, Is.EqualTo(expectedExperience).Within(1));
        Assert.That(pmc.CalculateLevel(expTable), Is.EqualTo(expectedLevel));
    }

    [Test]
    public void ConvertLegacyProgress_ExperiencePastTheTopLevel_ScalesWithTheTable()
    {
        var migration = DI.GetInstance().GetService<ConvertLegacyProgress>();
        var expTable = DI.GetInstance().GetService<GlobalTable>().Configuration.Exp.Level.ExperienceTable;
        var pmc = new PmcData { Info = new CharacterInfo { Experience = 100_000_000 } };

        migration.ConvertExperience(pmc);

        Assert.That(pmc.Info.Experience, Is.GreaterThan(expTable.Sum(level => level.Experience)));
        Assert.That(pmc.CalculateLevel(expTable), Is.EqualTo(expTable.Length));
    }

    [Test]
    public void ConvertLegacyProgress_ProfileFromBefore10_SwapsQuestStandingForTheNewRewards()
    {
        var migration = DI.GetInstance().GetService<ConvertLegacyProgress>();
        var quests = DI.GetInstance().GetService<TemplateTable>().Quests;
        var pmc = new PmcData
        {
            Info = new CharacterInfo { Experience = 100_000_000 },
            TradersInfo = new Dictionary<MongoId, TraderInfo>
            {
                [Traders.MECHANIC] = new()
                {
                    Standing = 1,
                    LoyaltyLevel = 4,
                    SalesSum = 0,
                },
                [Traders.SKIER] = new()
                {
                    Standing = 0.5,
                    LoyaltyLevel = 2,
                    SalesSum = 0,
                },
                [Traders.PRAPOR] = new()
                {
                    Standing = 2,
                    LoyaltyLevel = 2,
                    SalesSum = 0,
                },
            },
            Quests =
            [
                TypedQuest(AShooterBornInHeaven, QuestStatusEnum.Success),
                TypedQuest(ChemicalPart4, QuestStatusEnum.Fail),
                TypedQuest(QuestAddedIn1X, QuestStatusEnum.Success),
            ],
        };
        var mechanicReward = quests[AShooterBornInHeaven]
            .Rewards!["Success"]
            .Where(reward => reward.Type == RewardType.TraderStanding && reward.Target == Traders.MECHANIC.ToString())
            .Sum(reward => reward.Value ?? 0);

        migration.ConvertStanding(pmc);

        var mechanic = pmc.TradersInfo[Traders.MECHANIC];
        var mechanicLevels = DI.GetInstance().GetService<TradersTable>().GetTrader(Traders.MECHANIC)!.Base.LoyaltyLevels!;
        Assert.That(mechanic.Standing, Is.EqualTo(1 - 0.03 + mechanicReward).Within(0.001));
        Assert.That(mechanic.LoyaltyLevel, Is.EqualTo(Math.Min(4, mechanicLevels.Count(level => level.MinStanding <= mechanic.Standing))));
        Assert.That(pmc.TradersInfo[Traders.SKIER].Standing, Is.EqualTo(0.75).Within(0.001));
        Assert.That(pmc.TradersInfo[Traders.PRAPOR].Standing, Is.EqualTo(2));
    }

    [TestCase(HealthCarePrivacy, ColleaguesFlag, true)]
    [TestCase(Colleagues, ColleaguesFlag, false)]
    [TestCase(HealthCarePrivacy, GloryToCpsuRewardFlag, false)]
    [TestCase(HealthCarePrivacy, DialogueFlag, false)]
    public void ClearUnearnedQuestFlags_TraderFlagSet_IsPickedUpWhenNoCompletedQuestOwnsIt(string completed, string flag, bool expected)
    {
        var profile = Profile(Quest(completed, 4));
        profile["characters"]!["pmc"]!["Variables"] = new JsonObject { [flag] = 1 };

        Assert.That(CanMigrate(ClearUnearnedFlags(), profile), Is.EqualTo(expected));
    }

    [TestCase("Standard", true)]
    [TestCase("SPT Developer", false)]
    public void ClearUnearnedQuestFlags_FlagFromTheProfileTemplate_IsKept(string edition, bool expected)
    {
        var profile = Profile(Quest(HealthCarePrivacy, 4));
        profile["info"] = new JsonObject { ["edition"] = edition };
        profile["characters"]!["pmc"]!["Info"] = new JsonObject { ["Side"] = "Bear" };
        profile["characters"]!["pmc"]!["Variables"] = new JsonObject { [ColleaguesFlag] = 1 };

        Assert.That(CanMigrate(ClearUnearnedFlags(), profile), Is.EqualTo(expected));
    }

    [Test]
    public void ClearUnearnedQuestFlags_FlagOfAnotherQuestInTheGroup_IsSwappedForTheQuestsOwn()
    {
        var pmc = new PmcData
        {
            Quests = [TypedQuest(AllIsRevealed, QuestStatusEnum.Success), TypedQuest(HealthCarePrivacy, QuestStatusEnum.Success)],
            Variables = new Dictionary<MongoId, int>
            {
                { PopulationCensusFlag, 1 },
                { ColleaguesFlag, 1 },
                { DialogueFlag, 1 },
            },
        };

        ClearUnearnedFlags().Clear(pmc, "Standard", "Bear");

        Assert.That(pmc.Variables.Keys.Select(key => key.ToString()), Is.EquivalentTo(new[] { AllIsRevealedFlag, DialogueFlag }));
    }

    private static ClearUnearnedQuestFlags ClearUnearnedFlags()
    {
        return new ClearUnearnedQuestFlags(
            DI.GetInstance().GetService<QuestVariableHelper>(),
            DI.GetInstance().GetService<TemplateTable>(),
            DI.GetInstance().GetService<JsonUtil>()
        );
    }

    private static QuestStatus TypedQuest(string questId, QuestStatusEnum status)
    {
        return new QuestStatus
        {
            QId = questId,
            StartTime = 0,
            Status = status,
            StatusTimers = [],
        };
    }

    private static bool CanMigrate(IProfileMigration migration, JsonObject profile)
    {
        return migration.CanMigrate(profile, new ProfileMigrationContext(), []);
    }

    private static JsonObject Profile(params JsonObject[] quests)
    {
        return new JsonObject { ["characters"] = new JsonObject { ["pmc"] = new JsonObject { ["Quests"] = new JsonArray(quests) } } };
    }

    private static JsonObject Quest(string questId, int status)
    {
        return new JsonObject
        {
            ["qid"] = questId,
            ["status"] = status,
            ["startTime"] = 0,
            ["statusTimers"] = new JsonObject { [status.ToString()] = 0 },
        };
    }
}
