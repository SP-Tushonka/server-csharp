using NUnit.Framework;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Migration.Migrations._5._0;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Eft.Quests;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Server;
using SPTarkov.Server.Core.Utils;

namespace UnitTests.Tests.Helpers;

[TestFixture]
public class QuestChapterStartTests
{
    private static readonly MongoId TourQuest = new("6895bbb0e7dac53c7c08797b");
    private static readonly MongoId LabyrinthStarter = new("68e3a3abf1bccd83c50a5887");
    private static readonly MongoId LabyrinthChapter = new("68e3a35002661eb2d30ce387");
    private static readonly MongoId LabyrinthFirstTask = new("68e3a3bc02661eb2d30ce389");
    private static readonly MongoId PlayerTrader = new("67f7af56c117b6140af2a607");
    private static readonly MongoId BlueFireChapter = new("68e784b7fa3f1fa3770094ba");
    private static readonly MongoId BlueFireTalk = new("6a04b0b7d4b07b5ef1064e38");
    private static readonly MongoId BlueFireSell = new("67b892b832f50fb7ec084426");
    private static readonly MongoId BlueFireKeep = new("67b892ba0e9aad30720bfc56");
    private static readonly MongoId BlueFireAfterDeal = new("67b892bb1c013f0fcb058246");
    private static readonly MongoId BoreasChapter = new("69d38381cea4b428690ea1d9");
    private static readonly MongoId BoreasUpperLevels = new("69bbfae89ce356593c0e2f35");
    private static readonly MongoId SideHustle = new("6ac4c42976842fabb501d5b8");
    private static readonly MongoId Doxed = new("6ac4c726a3ea5ab42a074d3a");
    private static readonly MongoId UnheardDocumentsTask = new("67ced01df816f16d9a00d586");
    private static readonly MongoId UnheardDocumentsGate = new("694a6c7b2ff4f21af6040103");
    private static readonly MongoId EvidenceHandOver = new("67bdeeee884b40ea9d08b5c4");
    private static readonly MongoId EvidenceContainerTask = new("692d64d15848ea322008ffd1");
    private static readonly MongoId EvidenceContainerRequested = new("692d6e97fd26fb2545858071");
    private static readonly MongoId CultistChapter = new("6903d779fdfc4078740a4bd0");
    private static readonly MongoId CultistSymbolsTask = new("68e79a92aded99fd1a06023c");
    private static readonly MongoId CultistKillTask = new("68e79a966656898e78015019");
    private static readonly MongoId CultistLead = new("69152d020a086d181f00a0e9");
    private static readonly MongoId CultistLeadTask = new("69152d0baf875c1a1b0840bf");
    private static readonly MongoId CultistNextTask = new("68588ec88b0cb7b6f80f9339");
    private static readonly MongoId CultistNote = new("689b52ff147eeab4410ecd16");

    private QuestHelper _questHelper = default!;
    private RepairStoryChapters _repairStoryChapters = default!;
    private SaveServer _saveServer = default!;

    [SetUp]
    public void Setup()
    {
        _questHelper = DI.GetInstance().GetService<QuestHelper>();
        _repairStoryChapters = DI.GetInstance().GetService<RepairStoryChapters>();
        _saveServer = DI.GetInstance().GetService<SaveServer>();
    }

    [TestCase(QuestStatusEnum.Started)]
    [TestCase(QuestStatusEnum.Success)]
    public void GetClientQuests_UnheardDocumentsTaskReached_KeepsTheirGateInTheProfileOnly(QuestStatusEnum taskStatus)
    {
        var sessionId = AddProfile(TourQuest);
        AddQuest(sessionId, UnheardDocumentsTask, taskStatus);

        var listed = _questHelper.GetClientQuests(sessionId);

        var gate = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!.Quests!.Single(q => q.QId == UnheardDocumentsGate);
        Assert.That(gate.Status, Is.EqualTo(taskStatus));
        Assert.That(listed.Any(q => q.Id == UnheardDocumentsGate), Is.False);
    }

    [Test]
    public void GetClientQuests_TourDone_StartsTheLabyrinthVisitTaskButNotTheChapter()
    {
        var sessionId = AddProfile(TourQuest);

        _questHelper.GetClientQuests(sessionId);

        var quests = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!.Quests!;
        Assert.That(quests.Any(q => q.QId == LabyrinthStarter && q.Status == QuestStatusEnum.Started), Is.True);
        Assert.That(quests.Any(q => q.QId == LabyrinthChapter), Is.False);
    }

    [Test]
    public void GetClientQuests_VisitTaskDone_StartsTheChapterAndItsFirstTask()
    {
        var sessionId = AddProfile(TourQuest, LabyrinthStarter);

        _questHelper.GetClientQuests(sessionId);

        var quests = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!.Quests!;
        Assert.That(quests.Any(q => q.QId == LabyrinthChapter && q.Status == QuestStatusEnum.Started), Is.True, "chapter");
        Assert.That(quests.Any(q => q.QId == LabyrinthFirstTask && q.Status == QuestStatusEnum.Started), Is.True, "first task");
    }

    [Test]
    public void GetClientQuests_TaskStartedInRaid_StartsItsChapter()
    {
        // Blue Fire's first task is started by the client when its note is read in raid
        var blueFireChapter = new MongoId("68e784b7fa3f1fa3770094ba");
        var blueFireFirstTask = new MongoId("67b892b338076c36e50abfb5");
        var sessionId = AddProfile();
        _saveServer
            .GetProfile(sessionId)
            .CharacterData!.PmcData!.Quests!.Add(
                new QuestStatus
                {
                    QId = blueFireFirstTask,
                    StartTime = 0,
                    Status = QuestStatusEnum.Started,
                    StatusTimers = new Dictionary<QuestStatusEnum, double> { { QuestStatusEnum.Started, 0 } },
                }
            );

        _questHelper.GetClientQuests(sessionId);

        var quests = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!.Quests!;
        Assert.That(quests.Any(q => q.QId == blueFireChapter && q.Status == QuestStatusEnum.Started), Is.True);
    }

    [Test]
    public void GetClientQuests_PreviousChapterTaskDone_StartsTheUngatedTask()
    {
        // Falling Skies' second task has no start conditions, live starts it the moment the first task is done
        var fallingSkiesStarter = new MongoId("6914f60df06f0ee753006191");
        var firstTask = new MongoId("68dfa85efdedf14d640a6ee0");
        var praporTask = new MongoId("678f6bd1e8d46e40ff021605");

        var shown = _questHelper.GetClientQuests(AddProfile(fallingSkiesStarter));
        Assert.That(shown.Any(q => q.Id == praporTask), Is.False, "first task open");

        shown = _questHelper.GetClientQuests(AddProfile(fallingSkiesStarter, firstTask));
        Assert.That(shown.Single(q => q.Id == praporTask).SptStatus, Is.EqualTo(QuestStatusEnum.Started), "first task done");
    }

    [Test]
    public void GetClientQuests_KermanGaveTheCultistLead_StartsTheChapterWithTheTaskOfTheLead()
    {
        var sessionId = AddProfile(TourQuest, CultistLead);

        _questHelper.GetClientQuests(sessionId);

        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        Assert.That(pmc.GetQuestStatus(CultistChapter), Is.EqualTo(QuestStatusEnum.Started), "chapter");
        Assert.That(pmc.GetQuestStatus(CultistLeadTask), Is.EqualTo(QuestStatusEnum.Started), "task of the lead");
        Assert.That(pmc.Quests!.Any(q => q.QId == CultistSymbolsTask || q.QId == CultistKillTask), Is.False, "other starts");
        Assert.That(pmc.Quests!.Any(q => q.QId == CultistNextTask), Is.False, "next task");
    }

    [TestCase("68e79a92aded99fd1a06023c")]
    [TestCase("68e79a966656898e78015019")]
    [TestCase("69152d0baf875c1a1b0840bf")]
    public void GetClientQuests_OneOfTheCultistStartsDone_StartsTheNextTaskOnly(string start)
    {
        var sessionId = AddProfile(TourQuest, new MongoId(start));
        AddQuest(sessionId, CultistChapter, QuestStatusEnum.Started);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.CompletableItems = new Dictionary<MongoId, bool> { { CultistNote, true } };

        _questHelper.GetClientQuests(sessionId);

        Assert.That(pmc.GetQuestStatus(CultistNextTask), Is.EqualTo(QuestStatusEnum.Started), "next task");
        foreach (var other in new[] { CultistSymbolsTask, CultistKillTask, CultistLeadTask })
        {
            Assert.That(pmc.Quests!.Any(q => q.QId == other), Is.EqualTo(other == new MongoId(start)), other.ToString());
        }
    }

    [TestCase(2, "67b892b6b4c09aae5309c275", "6a04fa8fdbe08101c1015160")]
    [TestCase(3, "6a04fa8fdbe08101c1015160", "67b892b6b4c09aae5309c275")]
    public void GetClientQuests_BlueFireFragmentHandedOver_StartsOnlyTheTaskOfItsPath(int path, string expected, string other)
    {
        var sessionId = AddProfile(new MongoId("67b892b338076c36e50abfb5"), new MongoId("67b892b4884d39aaea04ef26"));
        AddQuest(sessionId, BlueFireChapter, QuestStatusEnum.Started);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Variables![new MongoId("6a04f439a20c93e80120d5c9")] = path;

        _questHelper.GetClientQuests(sessionId);

        Assert.That(pmc.GetQuestStatus(new MongoId(expected)), Is.EqualTo(QuestStatusEnum.Started), "expected");
        Assert.That(pmc.Quests!.Any(q => q.QId == new MongoId(other)), Is.False, "other");
        Assert.That(pmc.Quests!.Any(q => q.QId == BlueFireSell || q.QId == BlueFireKeep), Is.False, "deal");
        Assert.That(pmc.GetQuestStatus(BlueFireChapter), Is.EqualTo(QuestStatusEnum.Started), "chapter");
    }

    [Test]
    public void RepairStoryChapters_BlueFireClosedBeforeTheDeviceFromBoreasCounted_ReopensTheChapter()
    {
        var sessionId = AddProfile(
            BlueFireChapter,
            new MongoId("67b892b338076c36e50abfb5"),
            new MongoId("67b892b4884d39aaea04ef26"),
            new MongoId("69bbc4af341ea9456d09f65b")
        );
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Variables![new MongoId("6a04f439a20c93e80120d5c9")] = 3;

        _repairStoryChapters.Repair(pmc);
        _questHelper.GetClientQuests(sessionId);

        Assert.That(pmc.GetQuestStatus(BlueFireChapter), Is.EqualTo(QuestStatusEnum.Started), "chapter");
        Assert.That(pmc.GetQuestStatus(new MongoId("6a04fa8fdbe08101c1015160")), Is.EqualTo(QuestStatusEnum.Started), "talk");
    }

    [TestCase("6a04b0b7d4b07b5ef1064e38")]
    [TestCase("6a04fa8fdbe08101c1015160")]
    public void GetClientQuests_BlueFireTalkDone_StartsSellAndKeepTogether(string talkTask)
    {
        var sessionId = AddProfile(new MongoId(talkTask));
        AddQuest(sessionId, BlueFireChapter, QuestStatusEnum.Started);

        _questHelper.GetClientQuests(sessionId);

        var quests = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!.Quests!;
        Assert.That(quests.Single(q => q.QId == BlueFireSell).Status, Is.EqualTo(QuestStatusEnum.Started), "sell");
        Assert.That(quests.Single(q => q.QId == BlueFireKeep).Status, Is.EqualTo(QuestStatusEnum.Started), "keep");
        Assert.That(quests.Any(q => q.QId == BlueFireAfterDeal), Is.False, "next task");
    }

    [TestCase(QuestStatusEnum.Success, QuestStatusEnum.Fail)]
    [TestCase(QuestStatusEnum.Fail, QuestStatusEnum.Success)]
    public void GetClientQuests_BlueFireEitherBranchTaken_StartsTheNextTask(QuestStatusEnum sell, QuestStatusEnum keep)
    {
        var sessionId = AddProfile(BlueFireTalk);
        AddQuest(sessionId, BlueFireChapter, QuestStatusEnum.Started);
        AddQuest(sessionId, BlueFireSell, sell);
        AddQuest(sessionId, BlueFireKeep, keep);

        _questHelper.GetClientQuests(sessionId);

        var quests = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!.Quests!;
        Assert.That(quests.Single(q => q.QId == BlueFireAfterDeal).Status, Is.EqualTo(QuestStatusEnum.Started));
    }

    [Test]
    public void GetClientQuests_BlueFireLastTaskDoneAfterSelling_CompletesTheChapter()
    {
        // Keep failed and the tasks of the other paths were never given, the client cannot complete this itself
        var sessionId = AddProfile(BlueFireTalk, BlueFireSell, BlueFireAfterDeal, new MongoId("67b892bd55eaf7b06d011436"));
        AddQuest(sessionId, BlueFireChapter, QuestStatusEnum.Started);
        AddQuest(sessionId, BlueFireKeep, QuestStatusEnum.Fail);

        _questHelper.GetClientQuests(sessionId);

        var quests = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!.Quests!;
        Assert.That(quests.Single(q => q.QId == BlueFireChapter).Status, Is.EqualTo(QuestStatusEnum.Success));
    }

    [Test]
    public void CompleteQuest_BlueFireLastTask_ReportsTheChapterInTheSameResponse()
    {
        var postOffice = new MongoId("67b892bd55eaf7b06d011436");
        var sessionId = AddProfile(BlueFireTalk, BlueFireSell, BlueFireAfterDeal);
        AddQuest(sessionId, BlueFireChapter, QuestStatusEnum.Started);
        AddQuest(sessionId, BlueFireKeep, QuestStatusEnum.Fail);
        AddQuest(sessionId, postOffice, QuestStatusEnum.AvailableForFinish);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Bonuses = [];
        pmc.RepeatableQuests = [];

        var response = _questHelper.CompleteQuest(pmc, new CompleteQuestRequestData { QuestId = postOffice }, sessionId);

        var statuses = response.ProfileChanges[sessionId].QuestsStatus!;
        Assert.That(statuses.Any(q => q.QId == BlueFireChapter && q.Status == QuestStatusEnum.Success), Is.True);
    }

    [Test]
    public void GetClientQuests_BlueFireTaskStillRunning_KeepsTheChapterRunning()
    {
        var sessionId = AddProfile(BlueFireTalk, BlueFireSell);
        AddQuest(sessionId, BlueFireChapter, QuestStatusEnum.Started);
        AddQuest(sessionId, BlueFireKeep, QuestStatusEnum.Fail);

        _questHelper.GetClientQuests(sessionId);

        var quests = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!.Quests!;
        Assert.That(quests.Single(q => q.QId == BlueFireAfterDeal).Status, Is.EqualTo(QuestStatusEnum.Started), "next task");
        Assert.That(quests.Single(q => q.QId == BlueFireChapter).Status, Is.EqualTo(QuestStatusEnum.Started), "chapter");
    }

    [Test]
    public void GetClientQuests_TaskWhoseFailConditionHolds_IsNotStarted()
    {
        // Boreas' filters hand in fails once the Reserve elimination task runs, so it belongs to the other branch
        var sessionId = AddProfile(
            new MongoId("69a05d3ae6778aebac085ca5"),
            new MongoId("69a9bc08babf5c053607fef7"),
            new MongoId("69aaecdf174ff467ef0acc38"),
            new MongoId("69aafbfa47e01d12cc087d0f"),
            new MongoId("69b2bb74ac1e735d5c0f9a57"),
            new MongoId("69b04c7ff4183ed66406e50c")
        );
        AddQuest(sessionId, new MongoId("69d38381cea4b428690ea1d9"), QuestStatusEnum.Started);
        AddQuest(sessionId, new MongoId("69b052349776545e5a02076a"), QuestStatusEnum.Started);

        _questHelper.GetClientQuests(sessionId);

        var quests = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!.Quests!;
        Assert.That(quests.Any(q => q.QId == new MongoId("69b1ba3074141c146c03f9af")), Is.False);
    }

    [Test]
    public void GetClientQuests_BoreasTransportDialogue_StartsTheReserveTaskWhileTheTransportTaskRuns()
    {
        // Asking Prapor for transport sets 69b297fd, which starts the Reserve task before the tasks listed ahead of it
        var reserveTask = new MongoId("69b052349776545e5a02076a");
        var sessionId = AddProfile(
            new MongoId("69a05d3ae6778aebac085ca5"),
            new MongoId("69a9bc08babf5c053607fef7"),
            new MongoId("69aaecdf174ff467ef0acc38")
        );
        AddQuest(sessionId, new MongoId("69d38381cea4b428690ea1d9"), QuestStatusEnum.Started);
        AddQuest(sessionId, new MongoId("69aafbfa47e01d12cc087d0f"), QuestStatusEnum.Started);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;

        _questHelper.GetClientQuests(sessionId);
        Assert.That(pmc.Quests!.Any(q => q.QId == reserveTask), Is.False, "before the dialogue");

        pmc.Variables![new MongoId("69b297fd9fd8730942edc1f7")] = 1;
        _questHelper.GetClientQuests(sessionId);

        Assert.That(pmc.Quests!.Single(q => q.QId == reserveTask).Status, Is.EqualTo(QuestStatusEnum.Started), "after the dialogue");
    }

    [TestCase(1, QuestStatusEnum.Success, "69b04c7ff4183ed66406e50c", "69ba7a57df4943bf320ec69d", false)]
    [TestCase(2, QuestStatusEnum.Fail, "69ba7a57df4943bf320ec69d", "69b04c7ff4183ed66406e50c", true)]
    public void GetClientQuests_BoreasTransportAskedFor_SendsThePlayerToTheOtherTrader(
        int firstAsked,
        QuestStatusEnum praporAskedFirst,
        string expected,
        string other,
        bool btrTaskStarted
    )
    {
        var sessionId = AddProfile(new MongoId("69aafbfa47e01d12cc087d0f"));
        AddQuest(sessionId, BoreasChapter, QuestStatusEnum.Started);
        AddQuest(sessionId, new MongoId("69ba68f4a50582c0b80e7659"), praporAskedFirst);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.TradersInfo![Traders.BTR] = new TraderInfo { LoyaltyLevel = 1, Unlocked = true };
        pmc.Variables![new MongoId("69ba66693bc50a7ca0fb1809")] = firstAsked;

        _questHelper.GetClientQuests(sessionId);

        Assert.That(pmc.GetQuestStatus(new MongoId(expected)), Is.EqualTo(QuestStatusEnum.Started), "expected");
        Assert.That(pmc.Quests!.Any(q => q.QId == new MongoId(other)), Is.False, "other");
        Assert.That(pmc.Quests!.Any(q => q.QId == new MongoId("69b2c6beb8ae58006c084f73")), Is.EqualTo(btrTaskStarted), "BTR task");
    }

    [TestCase("68cd7d6d9510d63fdb05a76a", 0, "69b1ba3074141c146c03f9af")]
    [TestCase("679cdee4ce3a208fee0ad657", 0, "69b2b0cc0a7db6b331031267")]
    [TestCase("68cd7d6d9510d63fdb05a76a", 1, "69b052349776545e5a02076a")]
    [TestCase("679cdee4ce3a208fee0ad657", 1, "69b052349776545e5a02076a")]
    public void GetClientQuests_BoreasPraporAskedSecond_StartsOneTask(string caseQuest, int praporChoice, string expected)
    {
        // Prapor's second conversation only stores a choice while the armored case is undecided
        string[] branches = ["69b052349776545e5a02076a", "69b1ba3074141c146c03f9af", "69b2b0cc0a7db6b331031267"];
        var sessionId = AddProfile(
            new MongoId("69aafbfa47e01d12cc087d0f"),
            new MongoId("69ba7a57df4943bf320ec69d"),
            new MongoId(caseQuest)
        );
        AddQuest(sessionId, BoreasChapter, QuestStatusEnum.Started);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Variables![new MongoId("69ba66693bc50a7ca0fb1809")] = 2;
        pmc.Variables[new MongoId("69b297fd9fd8730942edc1f7")] = praporChoice;

        _questHelper.GetClientQuests(sessionId);

        foreach (var task in branches)
        {
            Assert.That(pmc.Quests!.Any(q => q.QId == new MongoId(task)), Is.EqualTo(task == expected), task);
        }
    }

    [TestCase(1, "69b052349776545e5a02076a")]
    [TestCase(2, "69b1ba3074141c146c03f9af")]
    [TestCase(3, "69b2b0cc0a7db6b331031267")]
    public void GetClientQuests_BoreasTransportChoice_StartsOnlyItsBranch(int choice, string branchTask)
    {
        // Prapor's transport line stores 1 for the Reserve task, 2 for the filters and 3 for the AMG-10 fluid
        string[] branches = ["69b052349776545e5a02076a", "69b1ba3074141c146c03f9af", "69b2b0cc0a7db6b331031267"];
        var sessionId = AddProfile(
            new MongoId("69a05d3ae6778aebac085ca5"),
            new MongoId("69a9bc08babf5c053607fef7"),
            new MongoId("69aaecdf174ff467ef0acc38"),
            new MongoId("69aafbfa47e01d12cc087d0f")
        );
        AddQuest(sessionId, new MongoId("69d38381cea4b428690ea1d9"), QuestStatusEnum.Started);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Variables![new MongoId("69b297fd9fd8730942edc1f7")] = choice;

        _questHelper.GetClientQuests(sessionId);

        foreach (var task in branches)
        {
            Assert.That(pmc.Quests!.Any(q => q.QId == new MongoId(task)), Is.EqualTo(task == branchTask), task);
        }
    }

    [TestCase(1, "69b052349776545e5a02076a")]
    [TestCase(2, "69b1ba3074141c146c03f9af")]
    public void GetClientQuests_BoreasReserveOrFiltersDone_StartsTheFluidTask(int choice, string branchTask)
    {
        var fluidTask = new MongoId("69f051ae0a5238af8b00e11c");
        var sessionId = AddProfile(
            new MongoId("69a05d3ae6778aebac085ca5"),
            new MongoId("69a9bc08babf5c053607fef7"),
            new MongoId("69aaecdf174ff467ef0acc38"),
            new MongoId("69aafbfa47e01d12cc087d0f"),
            new MongoId(branchTask)
        );
        AddQuest(sessionId, new MongoId("69d38381cea4b428690ea1d9"), QuestStatusEnum.Started);
        AddQuest(sessionId, new MongoId("69b04c7ff4183ed66406e50c"), QuestStatusEnum.Started);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Variables![new MongoId("69b297fd9fd8730942edc1f7")] = choice;

        _questHelper.GetClientQuests(sessionId);

        Assert.That(pmc.Quests!.Single(q => q.QId == fluidTask).Status, Is.EqualTo(QuestStatusEnum.Started));
    }

    [TestCase("68cbcdc4c964ab83cc0c928e", "68c00c0ee726287ae60edd72", "678f6bd1e8d46e40ff021605")]
    [TestCase("68cbd33676fe74b1e80bfd91", "6909e9db9ce51fc8cd014c6e", "68c6aa0e2f0a1d31380ad618")]
    [TestCase("68e3a35002661eb2d30ce387", "68e3a3d2ff05916c250a898b", "68ffdaf2853a782081039a16")]
    [TestCase("6900927ab7d28358f80b9421", "67ced01a39a6a1807f093ec5", "67ced01df816f16d9a00d586")]
    [TestCase("6900927ab7d28358f80b9421", "68ee528e14656881d50657bf", "67ced01df816f16d9a00d586")]
    public void GetClientQuests_TaskWithSecondRoute_StartsWithoutTheTaskListedBeforeIt(string chapter, string prerequisite, string task)
    {
        // Falling Skies after the older plane quest, the Tour drainage task after the Labs keycard, Labyrinth's last task
        // after #3 and The Unheard's hidden room after #13 or #14
        var sessionId = AddProfile(new MongoId(prerequisite));
        AddQuest(sessionId, new MongoId(chapter), QuestStatusEnum.Started);

        _questHelper.GetClientQuests(sessionId);

        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        Assert.That(pmc.Quests!.Single(q => q.QId == new MongoId(task)).Status, Is.EqualTo(QuestStatusEnum.Started));
    }

    [Test]
    public void GetClientQuests_BoreasBtrDriverHelps_StartsTheBranchOfTheSideTaken(
        [Values] bool btrDriverAskedFirst,
        [Values("69b2c6beb8ae58006c084f73", "69b41843dc22acbf90051e3f", "69b3e0d4eeea23ab5601d62d")] string started
    )
    {
        // Each hidden helper fails once its side's quest is done, The Price of Independence or Choose Your Friends Wisely
        string[] branches = ["69b41843dc22acbf90051e3f", "69b2c6beb8ae58006c084f73", "69b3e0d4eeea23ab5601d62d"];
        var sessionId = AddProfile(
            new MongoId("69a05d3ae6778aebac085ca5"),
            new MongoId("69a9bc08babf5c053607fef7"),
            new MongoId("69aaecdf174ff467ef0acc38"),
            new MongoId("69aafbfa47e01d12cc087d0f")
        );
        AddQuest(sessionId, new MongoId("69d38381cea4b428690ea1d9"), QuestStatusEnum.Started);
        var btrHelper = started == "69b41843dc22acbf90051e3f" ? QuestStatusEnum.Fail : QuestStatusEnum.Started;
        AddQuest(sessionId, new MongoId("69fb04933bca906c71052ddc"), btrHelper);
        var skierHelper = started == "69b3e0d4eeea23ab5601d62d" ? QuestStatusEnum.Fail : QuestStatusEnum.Started;
        AddQuest(sessionId, new MongoId("69eb680847f27502e600de57"), skierHelper);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        if (btrDriverAskedFirst)
        {
            pmc.Variables![new MongoId("69ba66693bc50a7ca0fb1809")] = 2;
        }
        else
        {
            AddQuest(sessionId, new MongoId("69b04c7ff4183ed66406e50c"), QuestStatusEnum.Success);
        }

        pmc.TradersInfo![new MongoId("656f0f98d80a697f855d34b1")] = new TraderInfo
        {
            LoyaltyLevel = 1,
            Standing = 0,
            Unlocked = true,
        };

        _questHelper.GetClientQuests(sessionId);

        Assert.That(pmc.Quests!.Single(q => q.QId == new MongoId(started)).Status, Is.EqualTo(QuestStatusEnum.Started), "started");
        foreach (var task in branches.Where(task => task != started))
        {
            Assert.That(pmc.Quests!.Any(q => q.QId == new MongoId(task)), Is.False, task);
        }
    }

    [TestCase(3600, false)]
    [TestCase(-3600, true)]
    public void GetClientQuests_QuestOnUnlockTimer_ListedOnceTheTimerRunsOut(int secondsLeft, bool listed)
    {
        var bitcoinsTask = new MongoId("67bc9eda1d99d6ebe5014b65");
        var sessionId = AddProfile();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Quests!.Add(
            new QuestStatus
            {
                QId = bitcoinsTask,
                StartTime = 0,
                Status = QuestStatusEnum.AvailableAfter,
                StatusTimers = [],
                AvailableAfter = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + secondsLeft,
            }
        );

        Assert.That(_questHelper.GetClientQuests(sessionId).Any(q => q.Id == bitcoinsTask), Is.EqualTo(listed));
    }

    [TestCase("690936935d66e27c220e8feb", -60, QuestStatusEnum.Started)]
    [TestCase("6909376bc319f8808c038095", -60, QuestStatusEnum.Started)]
    [TestCase("6909376bc319f8808c038095", 60, QuestStatusEnum.AvailableAfter)]
    [TestCase("68caba4119f13a8d1b0ad3ac", -60, QuestStatusEnum.Started)]
    [TestCase("679cdd71af268e67ff086be8", -60, QuestStatusEnum.AvailableAfter)]
    public void StartFinishedWaits_TimerRanOut_StartsOnlyWhatNoDialogueHandsOut(string questId, int secondsLeft, QuestStatusEnum expected)
    {
        var sessionId = AddProfile();
        AddWait(sessionId, new MongoId(questId), secondsLeft);

        _questHelper.StartFinishedWaits(sessionId);

        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        Assert.That(pmc.GetQuestStatus(new MongoId(questId)), Is.EqualTo(expected));
    }

    [Test]
    public void GetCompleteProfile_SecondLeadWaitIsOver_LetsThePlayerAskKermanAgain()
    {
        var leadOpen = new MongoId("69092917c52a4be8f5de24a8");
        var sessionId = AddProfile(new MongoId("690936935d66e27c220e8feb"));
        AddWait(sessionId, new MongoId("6909376bc319f8808c038095"), -60);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.SessionId = sessionId;
        pmc.Bonuses = [];
        pmc.Variables![leadOpen] = 0;

        DI.GetInstance().GetService<ProfileController>().GetCompleteProfile(sessionId);

        Assert.That(pmc.Variables[leadOpen], Is.EqualTo(1));
    }

    [Test]
    public void CompleteQuest_FirstLeadWait_KeepsTheSecondLeadClosedForItsWait()
    {
        var firstWait = new MongoId("690936935d66e27c220e8feb");
        var leadOpen = new MongoId("69092917c52a4be8f5de24a8");
        var sessionId = AddProfile();
        AddQuest(sessionId, firstWait, QuestStatusEnum.AvailableForFinish);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.SessionId = sessionId;
        pmc.Bonuses = [];
        pmc.RepeatableQuests = [];
        pmc.Achievements = [];
        pmc.Variables![leadOpen] = 0;

        _questHelper.CompleteQuest(pmc, new CompleteQuestRequestData { QuestId = firstWait }, sessionId);

        Assert.That(pmc.GetQuestStatus(new MongoId("6909376bc319f8808c038095")), Is.EqualTo(QuestStatusEnum.AvailableAfter));
        Assert.That(pmc.Variables[leadOpen], Is.EqualTo(0));
    }

    [Test]
    public void GetClientQuests_EvidenceHandOverStarts_KeepsTheFirstLeadClosedForItsWait()
    {
        var sessionId = AddProfile();
        AddQuest(sessionId, EvidenceHandOver, QuestStatusEnum.Started);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Quests!.Single(quest => quest.QId == EvidenceHandOver).StatusTimers![QuestStatusEnum.Started] = now - 3600;

        _questHelper.GetClientQuests(sessionId);

        var wait = pmc.Quests!.Single(quest => quest.QId == new MongoId("690936935d66e27c220e8feb"));
        Assert.That(wait.Status, Is.EqualTo(QuestStatusEnum.AvailableAfter));
        Assert.That(wait.AvailableAfter, Is.EqualTo(now - 3600 + 172800));
    }

    [Test]
    public void GetClientQuests_FinishedChapter_StartsNoGatedTask()
    {
        var sessionId = AddProfile(new MongoId("69aafbfa47e01d12cc087d0f"));
        AddQuest(sessionId, new MongoId("69d38381cea4b428690ea1d9"), QuestStatusEnum.Success);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Variables![new MongoId("69b297fd9fd8730942edc1f7")] = 1;

        _questHelper.GetClientQuests(sessionId);

        Assert.That(pmc.Quests!.Any(q => q.QId == new MongoId("69b052349776545e5a02076a")), Is.False);
    }

    [TestCase(2, "69bbc4af341ea9456d09f65b", "69bbd63fcc93b653fd061f39")]
    [TestCase(3, "69bbd63fcc93b653fd061f39", "69bbc4af341ea9456d09f65b")]
    public void GetClientQuests_BoreasDoorCodeAskedFor_StartsOnlyTheTaskOfItsPath(int path, string expected, string other)
    {
        var sessionId = AddProfile(new MongoId("69baba34790f8452d305ae08"));
        AddQuest(sessionId, BoreasChapter, QuestStatusEnum.Started);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Variables![new MongoId("69bbb8deed658cb297b6e78c")] = path;

        _questHelper.GetClientQuests(sessionId);

        Assert.That(pmc.GetQuestStatus(new MongoId(expected)), Is.EqualTo(QuestStatusEnum.Started), "expected");
        Assert.That(pmc.Quests!.Any(q => q.QId == new MongoId(other)), Is.False, "other");
        Assert.That(pmc.Quests!.Any(q => q.QId == BoreasUpperLevels), Is.False, "next task");
        Assert.That(pmc.GetQuestStatus(BoreasChapter), Is.EqualTo(QuestStatusEnum.Started), "chapter");
    }

    [Test]
    public void GetClientQuests_BoreasDeviceMissingItsTask_KeepsTheChapterOpen()
    {
        // Value 1 asks for a task the database lacks
        var sessionId = AddProfile(new MongoId("69baba34790f8452d305ae08"));
        AddQuest(sessionId, BoreasChapter, QuestStatusEnum.Started);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Variables![new MongoId("69bbb8deed658cb297b6e78c")] = 1;

        _questHelper.GetClientQuests(sessionId);

        Assert.That(pmc.GetQuestStatus(BoreasChapter), Is.EqualTo(QuestStatusEnum.Started));
    }

    [TestCase("69bbc58ee9fd78340f05aba9")]
    [TestCase("69bbd63fcc93b653fd061f39")]
    public void GetClientQuests_BoreasDoorCodeReceived_StartsTheUpperLevelsTask(string codeTask)
    {
        var sessionId = AddProfile(new MongoId(codeTask));
        AddQuest(sessionId, BoreasChapter, QuestStatusEnum.Started);

        _questHelper.GetClientQuests(sessionId);

        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        Assert.That(pmc.GetQuestStatus(BoreasUpperLevels), Is.EqualTo(QuestStatusEnum.Started));
    }

    [TestCase(0, true)]
    [TestCase(1, true)]
    [TestCase(2, false)]
    [TestCase(3, true)]
    public void TaskStillComing_BoreasDoorCodePathChosen_RulesOutTheOtherPath(int path, bool expected)
    {
        var sessionId = AddProfile(new MongoId("69baba34790f8452d305ae08"));
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Variables![new MongoId("69bbb8deed658cb297b6e78c")] = path;

        var chapterHelper = DI.GetInstance().GetService<MainStoryChapterHelper>();
        var coming = chapterHelper.TaskStillComing(pmc, new MongoId("69bbd63fcc93b653fd061f39"));

        Assert.That(coming, Is.EqualTo(expected));
    }

    [Test]
    public void GetClientQuests_KermanAskedAboutContractors_StartsBoreasWithTheMechanicTask()
    {
        var sessionId = AddProfile(TourQuest, new MongoId("69fbd2a6abee5a6fcb03fac2"));

        _questHelper.GetClientQuests(sessionId);

        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        Assert.That(pmc.GetQuestStatus(new MongoId("69fbd3a50c305ca9a20553a6")), Is.EqualTo(QuestStatusEnum.Started), "task");
        Assert.That(pmc.GetQuestStatus(BoreasChapter), Is.EqualTo(QuestStatusEnum.Started), "chapter");
        Assert.That(pmc.Quests!.Any(q => q.QId == new MongoId("69a9bc08babf5c053607fef7")), Is.False, "cell tower");
    }

    [TestCase("69a05d3ae6778aebac085ca5")]
    [TestCase("69aae3aa97c076d9b503bceb")]
    [TestCase("69fbd3a50c305ca9a20553a6")]
    public void GetClientQuests_AnyBoreasEntryDone_StartsTheCellTowerTask(string entryTask)
    {
        // Boreas opens through one of three tasks that other quests start
        var boreasChapter = new MongoId("69d38381cea4b428690ea1d9");
        var cellTower = new MongoId("69a9bc08babf5c053607fef7");
        var sessionId = AddProfile(new MongoId(entryTask));
        AddQuest(sessionId, boreasChapter, QuestStatusEnum.Started);

        _questHelper.GetClientQuests(sessionId);

        var quests = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!.Quests!;
        Assert.That(quests.Single(q => q.QId == cellTower).Status, Is.EqualTo(QuestStatusEnum.Started));
    }

    [Test]
    public void GetClientQuests_RecordWrittenBackAsAvailableForStart_IsResolvedAgain()
    {
        // A raid save carries the client's AvailableForStart record for a task the server has since unlocked
        var fallingSkiesStarter = new MongoId("6914f60df06f0ee753006191");
        var firstTask = new MongoId("68dfa85efdedf14d640a6ee0");
        var praporTask = new MongoId("678f6bd1e8d46e40ff021605");
        var sessionId = AddProfile(fallingSkiesStarter, firstTask);
        var quests = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!.Quests!;
        quests.Add(
            new QuestStatus
            {
                QId = praporTask,
                StartTime = 0,
                Status = QuestStatusEnum.AvailableForStart,
                StatusTimers = [],
            }
        );

        var shown = _questHelper.GetClientQuests(sessionId);

        Assert.That(shown.Single(q => q.Id == praporTask).SptStatus, Is.EqualTo(QuestStatusEnum.Started));
        Assert.That(quests.Single(q => q.QId == praporTask).Status, Is.EqualTo(QuestStatusEnum.Started));
    }

    [Test]
    public void GetClientQuests_TaskAcceptedInDialogue_WaitsForThePlayer()
    {
        // Falling Skies task handed out by a Prapor dialogue line, unlocked by 678f6bd1
        var prerequisite = new MongoId("678f6bd1e8d46e40ff021605");
        var dialogueTask = new MongoId("678f9df57252f8f0ae02f2d6");
        var sessionId = AddProfile(prerequisite);

        var shown = _questHelper.GetClientQuests(sessionId);

        Assert.That(shown.Single(q => q.Id == dialogueTask).SptStatus, Is.EqualTo(QuestStatusEnum.AvailableForStart));
        Assert.That(_saveServer.GetProfile(sessionId).CharacterData!.PmcData!.Quests!.Any(q => q.QId == dialogueTask), Is.False);
    }

    [TestCase(QuestStatusEnum.Success, 0, QuestStatusEnum.Started)]
    [TestCase(QuestStatusEnum.Success, 1, QuestStatusEnum.Fail)]
    [TestCase(QuestStatusEnum.Started, 0, QuestStatusEnum.Fail)]
    [TestCase(QuestStatusEnum.Fail, 0, QuestStatusEnum.Fail)]
    public void GetClientQuests_EvidenceContainerTaskFailed_RestartsOnceTheEvidenceIsHandedOver(
        QuestStatusEnum handOver,
        int containerRequested,
        QuestStatusEnum expected
    )
    {
        var sessionId = AddProfile();
        AddQuest(sessionId, EvidenceHandOver, handOver);
        AddQuest(sessionId, EvidenceContainerTask, QuestStatusEnum.Fail);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Variables![EvidenceContainerRequested] = containerRequested;

        var shown = _questHelper.GetClientQuests(sessionId);

        Assert.That(shown.Single(q => q.Id == EvidenceContainerTask).SptStatus, Is.EqualTo(expected));
        Assert.That(pmc.GetQuestStatus(EvidenceContainerTask), Is.EqualTo(expected));
    }

    [Test]
    public void GetClientQuests_WithheldQuest_IsNotOffered()
    {
        // Green Corridor ships without start conditions but live never offers it to a fresh account
        var greenCorridor = new MongoId("639136d68ba6894d155e77cf");
        var sessionId = AddProfile();

        var shown = _questHelper.GetClientQuests(sessionId);

        Assert.That(shown.Any(q => q.Id == greenCorridor), Is.False);
    }

    [TestCase(0, false)]
    [TestCase(1, true)]
    [TestCase(2, false)]
    public void GetClientQuests_NewBeginning_OfferedOnlyAtItsPrestigeLevel(int prestigeLevel, bool offered)
    {
        // The first New Beginning asks for level 20 and prestige level 1
        var newBeginning = new MongoId("6aad73ddedf6e9696e0f60d4");
        var sessionId = AddProfile();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Info!.Level = 20;
        pmc.Info.SetPrestigeLevel(PrestigeGameModes.Pve, prestigeLevel);
        pmc.TradersInfo![Traders.RAGMAN] = new TraderInfo
        {
            LoyaltyLevel = 1,
            Standing = 0,
            Unlocked = true,
        };

        Assert.That(_questHelper.GetClientQuests(sessionId).Any(q => q.Id == newBeginning), Is.EqualTo(offered));
    }

    [Test]
    public void GetClientQuests_HiddenGate_OpensAtTheGroupValue()
    {
        // Health Care Privacy - Part 1 ships without start conditions, live offers it after three Therapist LL1 quests
        var healthCarePrivacy = new MongoId("5a68661a86f774500f48afb0");
        var firstTier = DI.GetInstance()
            .GetService<SPTarkov.Server.Core.Models.Spt.Tables.TemplateTable>()
            .VariableGroups.First(entry => entry.Id == "6a4e4ab3ecd1145894d00990")
            .Variables;
        var sessionId = AddProfile();
        var variables = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!.Variables!;
        foreach (var member in firstTier.Take(2))
        {
            variables[member] = 1;
        }

        Assert.That(_questHelper.GetClientQuests(sessionId).Any(q => q.Id == healthCarePrivacy), Is.False, "two quests");

        variables[firstTier[2]] = 1;

        Assert.That(_questHelper.GetClientQuests(sessionId).Any(q => q.Id == healthCarePrivacy), Is.True, "three quests");
    }

    [TestCase(1, 0, 2.0, false)]
    [TestCase(2, 0, 1.0, false)]
    [TestCase(2, 0, 1.05, true)]
    [TestCase(2, 1, 0.7, true)]
    public void GetClientQuests_HiddenGate_OpensPraporsSecondSetByEitherRoute(
        int loyaltyLevel,
        int secondTierQuests,
        double standing,
        bool listed
    )
    {
        // The Punisher - Part 1 and four more ship without start conditions. Live hands them out at Prapor loyalty 2
        // after the first loyalty 2 quest, or once his standing has passed 1.0 on loyalty 1 quests alone
        MongoId[] secondSet =
        [
            "59c512ad86f7741f0d09de9b",
            "669fa399033a3ce9870338a8",
            "6391359b9444fb141f4e6ee6",
            "60e71b9bbd90872cb85440f3",
            "64e7b9bffd30422ed03dad38",
        ];
        var sessionId = AddProfile();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.TradersInfo![Traders.PRAPOR].LoyaltyLevel = loyaltyLevel;
        pmc.TradersInfo[Traders.PRAPOR].Standing = standing;
        var secondTier = DI.GetInstance()
            .GetService<SPTarkov.Server.Core.Models.Spt.Tables.TemplateTable>()
            .VariableGroups.First(entry => entry.Id == "6a2688488bba18e0b0187a04")
            .Variables;
        foreach (var member in secondTier.Take(secondTierQuests))
        {
            pmc.Variables![member] = 1;
        }

        var quests = _questHelper.GetClientQuests(sessionId).Select(q => q.Id).ToHashSet();

        Assert.That(secondSet.Count(quests.Contains), Is.EqualTo(listed ? secondSet.Length : 0));
    }

    [TestCase(1, false)]
    [TestCase(2, true)]
    public void GetClientQuests_HiddenGate_OpensBigGameWithJaegersSecondLevel(int loyaltyLevel, bool listed)
    {
        // Big Game ships without start conditions, live hands it out with the rest of Jaeger's loyalty 2 quests
        var bigGame = new MongoId("64e7b971f9d6fa49d6769b44");
        var sessionId = AddProfile();
        _saveServer.GetProfile(sessionId).CharacterData!.PmcData!.TradersInfo![Traders.JAEGER] = new TraderInfo
        {
            LoyaltyLevel = loyaltyLevel,
            Standing = 0,
            Unlocked = true,
        };

        Assert.That(_questHelper.GetClientQuests(sessionId).Any(q => q.Id == bigGame), Is.EqualTo(listed));
    }

    [TestCase(1, QuestStatusEnum.Started, null, false, false)]
    [TestCase(2, null, null, false, false)]
    [TestCase(2, QuestStatusEnum.Started, null, true, false)]
    [TestCase(2, QuestStatusEnum.Success, QuestStatusEnum.Started, true, false)]
    [TestCase(2, QuestStatusEnum.Success, QuestStatusEnum.Success, true, true)]
    public void GetClientQuests_HiddenGate_OpensFactoryChiefThenBigGameForBears(
        int loyaltyLevel,
        QuestStatusEnum? justiceStatus,
        QuestStatusEnum? factoryChiefStatus,
        bool factoryChiefListed,
        bool bigGameListed
    )
    {
        var justice = new MongoId("5d25e43786f7740a212217fa");
        var factoryChief = new MongoId("60c0c018f7afb4354815096a");
        var bigGame = new MongoId("64e7b971f9d6fa49d6769b44");
        var sessionId = AddProfile();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Info!.Side = "Bear";
        pmc.TradersInfo![Traders.JAEGER] = new TraderInfo
        {
            LoyaltyLevel = loyaltyLevel,
            Standing = 0,
            Unlocked = true,
        };
        if (justiceStatus is not null)
        {
            AddQuest(sessionId, justice, justiceStatus.Value);
        }

        if (factoryChiefStatus is not null)
        {
            AddQuest(sessionId, factoryChief, factoryChiefStatus.Value);
        }

        var quests = _questHelper.GetClientQuests(sessionId).Select(q => q.Id).ToHashSet();

        Assert.That(quests.Contains(factoryChief), Is.EqualTo(factoryChiefListed), "Factory Chief");
        Assert.That(quests.Contains(bigGame), Is.EqualTo(bigGameListed), "Big Game");
    }

    [TestCase("Bear", "639136d68ba6894d155e77cf", "6391359b9444fb141f4e6ee6")]
    [TestCase("Usec", "6391359b9444fb141f4e6ee6", "639136d68ba6894d155e77cf")]
    public void GetClientQuests_PraporsSecondSet_HoldsTheQuestOfThePlayersSide(string side, string own, string other)
    {
        var sessionId = AddProfile();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Info!.Side = side;
        pmc.TradersInfo![Traders.PRAPOR].LoyaltyLevel = 2;

        pmc.TradersInfo[Traders.PRAPOR].Standing = 1;
        Assert.That(_questHelper.GetClientQuests(sessionId).Any(q => q.Id == own), Is.False, "standing too low");

        pmc.TradersInfo[Traders.PRAPOR].Standing = 1.05;
        var quests = _questHelper.GetClientQuests(sessionId).Select(q => q.Id).ToHashSet();

        Assert.That(quests.Contains(own), Is.True, "own side");
        Assert.That(quests.Contains(other), Is.False, "other side");
    }

    [TestCase("Bear", 0, false)]
    [TestCase("Bear", 1, true)]
    [TestCase("Usec", 1, false)]
    public void GetClientQuests_NewPaths_OfferedToBearsAfterAPeacekeeperQuest(string side, int finishedQuests, bool listed)
    {
        var newPaths = new MongoId("66aa58245ab22944110db6e9");
        var firstTier = DI.GetInstance()
            .GetService<SPTarkov.Server.Core.Models.Spt.Tables.TemplateTable>()
            .VariableGroups.First(entry => entry.Id == "6a5ba40fe5c4eaef5610f232")
            .Variables;
        var sessionId = AddProfile();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Info!.Side = side;
        pmc.TradersInfo![Traders.PEACEKEEPER] = new TraderInfo
        {
            LoyaltyLevel = 1,
            Standing = 0,
            Unlocked = true,
        };
        foreach (var member in firstTier.Take(finishedQuests))
        {
            pmc.Variables![member] = 1;
        }

        Assert.That(_questHelper.GetClientQuests(sessionId).Any(q => q.Id == newPaths), Is.EqualTo(listed));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void GetClientQuests_AHelpingHand_WaitsForIntroduction(bool introductionDone)
    {
        var savingTheMole = new MongoId("657315e4a6af4ab4b50f3459");
        var introduction = new MongoId("5d2495a886f77425cd51e403");
        var aHelpingHand = new MongoId("6752f6d83038f7df520c83e8");
        var sessionId = introductionDone ? AddProfile(savingTheMole, introduction) : AddProfile(savingTheMole);
        _saveServer.GetProfile(sessionId).CharacterData!.PmcData!.Info!.Level = 20;

        Assert.That(_questHelper.GetClientQuests(sessionId).Any(q => q.Id == aHelpingHand), Is.EqualTo(introductionDone));
    }

    [TestCase("5d25e2e286f77444001e2e48", "6a43a095bfef0cd74c298963", 4, false)]
    [TestCase("5d25e2e286f77444001e2e48", "6a43a095bfef0cd74c298963", 5, true)]
    [TestCase("5a27b7d686f77460d847e6a6", "6a5ba450a7851e16ce0bde44", 2, false)]
    [TestCase("5a27b7d686f77460d847e6a6", "6a5ba450a7851e16ce0bde44", 3, true)]
    public void GetClientQuests_GroupGate_OffersTheQuestAfterEnoughTraderQuests(string quest, string group, int finishedQuests, bool listed)
    {
        var members = DI.GetInstance()
            .GetService<SPTarkov.Server.Core.Models.Spt.Tables.TemplateTable>()
            .VariableGroups.First(entry => entry.Id == group)
            .Variables;
        var sessionId = AddProfile();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Info!.Side = "Bear";
        foreach (var trader in new[] { Traders.JAEGER, Traders.PEACEKEEPER })
        {
            pmc.TradersInfo![trader] = new TraderInfo
            {
                LoyaltyLevel = 2,
                Standing = 0,
                Unlocked = true,
            };
        }

        foreach (var member in members.Take(finishedQuests))
        {
            pmc.Variables![member] = 1;
        }

        Assert.That(_questHelper.GetClientQuests(sessionId).Any(q => q.Id == quest), Is.EqualTo(listed));
    }

    [TestCase(null, false)]
    [TestCase("6a8b0c564305286c149f1afb", true)]
    [TestCase("6a8b0be1f0aede6d537ffcad", true)]
    public void GetClientQuests_TrustButVerify_OfferedAfterTalkingToMechanic(string? variable, bool listed)
    {
        var trustButVerify = new MongoId("6a880acc9216d0f5aa078305");
        var sessionId = AddProfile();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        foreach (
            var trader in new[]
            {
                Traders.PRAPOR,
                Traders.THERAPIST,
                Traders.SKIER,
                Traders.PEACEKEEPER,
                Traders.MECHANIC,
                Traders.RAGMAN,
                Traders.JAEGER,
            }
        )
        {
            pmc.TradersInfo![trader] = new TraderInfo
            {
                LoyaltyLevel = 3,
                Standing = 3,
                Unlocked = true,
            };
        }

        if (variable is not null)
        {
            pmc.Variables![new MongoId(variable)] = 1;
        }

        Assert.That(_questHelper.GetClientQuests(sessionId).Any(q => q.Id == trustButVerify), Is.EqualTo(listed));
    }

    [TestCase(24, 1, false)]
    [TestCase(25, 0.9, false)]
    [TestCase(25, 1, true)]
    public void GetClientQuests_HiddenFenceQuest_NeedsLevelAndStanding(int level, double standing, bool listed)
    {
        var fenceQuest = new MongoId("6902443b0d98240ccf07e8b4");
        var members = DI.GetInstance()
            .GetService<SPTarkov.Server.Core.Models.Spt.Tables.TemplateTable>()
            .VariableGroups.First(entry => entry.Id == "69094225d8145bc52f99ca4f")
            .Variables;
        var sessionId = AddProfile();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Info!.Level = level;
        pmc.TradersInfo![Traders.FENCE] = new TraderInfo
        {
            LoyaltyLevel = 1,
            Standing = standing,
            Unlocked = true,
        };
        foreach (var member in members.Take(4))
        {
            pmc.Variables![member] = 1;
        }

        Assert.That(_questHelper.GetClientQuests(sessionId).Any(q => q.Id == fenceQuest), Is.EqualTo(listed));
    }

    [Test]
    public void GetClientQuests_CombatMedic_IsNotOffered()
    {
        var eagleOwl = new MongoId("5d25e29d86f7740a22516326");
        var combatMedic = new MongoId("5d25e2a986f77409dd5cdf2a");
        var sessionId = AddProfile(eagleOwl);

        Assert.That(_questHelper.GetClientQuests(sessionId).Any(q => q.Id == combatMedic), Is.False);
    }

    [TestCase(QuestStatusEnum.Started, false)]
    [TestCase(QuestStatusEnum.Success, true)]
    public void GetClientQuests_ScopeTheClearing_OfferedAfterAFamiliarFace(QuestStatusEnum status, bool listed)
    {
        var aFamiliarFace = new MongoId("6a763df2161e4b45b1015663");
        var scopeTheClearing = new MongoId("6a763f35ce9a947b4d0918b6");
        var sessionId = AddProfile();
        _saveServer.GetProfile(sessionId).CharacterData!.PmcData!.TradersInfo![Traders.SKIER] = new TraderInfo
        {
            LoyaltyLevel = 2,
            Standing = 0,
            Unlocked = true,
        };
        AddQuest(sessionId, aFamiliarFace, status);

        Assert.That(_questHelper.GetClientQuests(sessionId).Any(q => q.Id == scopeTheClearing), Is.EqualTo(listed));
    }

    [TestCase(QuestStatusEnum.Started, false)]
    [TestCase(QuestStatusEnum.Success, true)]
    public void GetClientQuests_ScopeTheClearingDone_OffersTheQuestsBehindIt(QuestStatusEnum status, bool listed)
    {
        var scopeTheClearing = new MongoId("6a763f35ce9a947b4d0918b6");
        var easeTheMove = new MongoId("6a764462e432ba0a190a7fe9");
        var cutDownToTheRoot = new MongoId("6a76466e752258ce02073d07");
        var sessionId = AddProfile();
        var traders = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!.TradersInfo!;
        traders[Traders.PEACEKEEPER] = new TraderInfo { LoyaltyLevel = 1, Unlocked = true };
        traders[Traders.JAEGER] = new TraderInfo { LoyaltyLevel = 1, Unlocked = true };
        AddQuest(sessionId, scopeTheClearing, status);

        var quests = _questHelper.GetClientQuests(sessionId);

        Assert.That(quests.Any(q => q.Id == easeTheMove), Is.EqualTo(listed));
        Assert.That(quests.Any(q => q.Id == cutDownToTheRoot), Is.EqualTo(listed));
    }

    [TestCase(QuestStatusEnum.Started, false)]
    [TestCase(QuestStatusEnum.Success, true)]
    [TestCase(QuestStatusEnum.Fail, true)]
    public void GetClientQuests_LastTourTask_StartsOnceTheEighthIsClosed(QuestStatusEnum eighthStatus, bool started)
    {
        var tourChapter = new MongoId("68cbd33676fe74b1e80bfd91");
        var eighthTask = new MongoId("69029e0aede95b6cf90c04f7");
        var lastTask = new MongoId("68c6a8551dfbf3fb78018562");
        var sessionId = AddProfile(
            TourQuest,
            "6895bed8e7dac53c7c08797d",
            "6895bf0872e2151e9e0a59fa",
            "6895bf1ecfb48128340d5a89",
            "6895bf42a3de8e8f1d0426a8",
            "6895bf915bcf5c38e90b83d8",
            "68c6a4ece3e3d7f69d0a5bd9",
            "6895bfa355ad4ab76001a1c9",
            "6895bfd30cb3a157480db00a",
            "68c6aa0e2f0a1d31380ad618"
        );
        AddQuest(sessionId, tourChapter, QuestStatusEnum.Started);
        AddQuest(sessionId, eighthTask, eighthStatus);

        _questHelper.GetClientQuests(sessionId);

        var quests = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!.Quests!;
        Assert.That(quests.Any(q => q.QId == lastTask && q.Status == QuestStatusEnum.Started), Is.EqualTo(started), "last task");
        Assert.That(quests.Single(q => q.QId == tourChapter).Status, Is.EqualTo(QuestStatusEnum.Started), "chapter");
    }

    [TestCase(false)]
    [TestCase(true)]
    public void GetClientQuests_HiddenMechanicQuest_StartsAfterTheSecondTourTask(bool secondDone)
    {
        var hiddenQuest = new MongoId("6909e9db9ce51fc8cd014c6e");
        var sessionId = secondDone ? AddProfile(TourQuest, "6895bed8e7dac53c7c08797d") : AddProfile(TourQuest);

        _questHelper.GetClientQuests(sessionId);

        var quests = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!.Quests!;
        Assert.That(quests.Any(q => q.QId == hiddenQuest && q.Status == QuestStatusEnum.Started), Is.EqualTo(secondDone));
    }

    [Test]
    public void GetClientQuests_HiddenGate_OpensPraporsFirstQuestsOnTheFirstVisit()
    {
        // Debut, Search Mission and Shooting Cans ship without start conditions, live offers them with Prapor's greeting
        MongoId[] firstQuests = ["5936d90786f7742b1420ba5b", "5fd9fad9c1ce6b1a3b486d00", "657315df034d76585f032e01"];
        var sessionId = AddProfile();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;

        Assert.That(_questHelper.GetClientQuests(sessionId).Count(q => firstQuests.Contains(q.Id)), Is.EqualTo(0), "not visited");

        pmc.Variables![new MongoId("691dd30b70f5b6b0de266a14")] = 1;

        Assert.That(_questHelper.GetClientQuests(sessionId).Count(q => firstQuests.Contains(q.Id)), Is.EqualTo(3), "visited");
    }

    [TestCase(null, false)]
    [TestCase(QuestStatusEnum.AvailableForStart, false)]
    [TestCase(QuestStatusEnum.Started, true)]
    [TestCase(QuestStatusEnum.Success, true)]
    public void GetClientQuests_HiddenGate_OpensOnceTheOtherQuestIsAccepted(QuestStatusEnum? easyMoneyStatus, bool listed)
    {
        // Provide Viewership ships without start conditions, live offers it when Easy Money - Part 2 is accepted
        var provideViewership = new MongoId("675c15fbf7da9792a4059871");
        var sessionId = AddProfile();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.TradersInfo![Traders.REF] = new TraderInfo
        {
            LoyaltyLevel = 1,
            Standing = 0,
            Unlocked = true,
        };
        if (easyMoneyStatus is not null)
        {
            pmc.Quests!.Add(
                new QuestStatus
                {
                    QId = "6834158f2f0e2a7eb90b62c8",
                    StartTime = 0,
                    Status = easyMoneyStatus.Value,
                    StatusTimers = [],
                }
            );
        }

        Assert.That(_questHelper.GetClientQuests(sessionId).Any(q => q.Id == provideViewership), Is.EqualTo(listed));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void GetClientQuests_QuestStartedWithAChapter_IsStartedOnceTheChapterRuns(bool boreasRunning)
    {
        // The hidden tracker of Boreas side tasks has no start conditions, live starts it together with the chapter
        var tracker = new MongoId("6a0447bccc5a801e9d03825e");
        var sessionId = AddProfile();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        if (boreasRunning)
        {
            pmc.Quests!.Add(
                new QuestStatus
                {
                    QId = "69d38381cea4b428690ea1d9",
                    StartTime = 0,
                    Status = QuestStatusEnum.Started,
                    StatusTimers = [],
                }
            );
        }

        var listed = _questHelper.GetClientQuests(sessionId).FirstOrDefault(q => q.Id == tracker);

        Assert.That(listed?.SptStatus, Is.EqualTo(boreasRunning ? QuestStatusEnum.Started : (QuestStatusEnum?)null));
    }

    [Test]
    public void GetClientQuests_ArmoredCaseCraftQuest_OfferedWhileMechanicsQuestRuns()
    {
        // Mechanic only offers the line that accepts this quest while the quest is listed as available
        var craftQuest = new MongoId("68dbf539675bd8efd403ec10");
        var mechanicQuest = new MongoId("67bc86024e7dbc3aa202431b");
        var sessionId = AddProfile();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.TradersInfo![Traders.MECHANIC].LoyaltyLevel = 4;

        Assert.That(_questHelper.GetClientQuests(sessionId).Any(q => q.Id == craftQuest), Is.False, "before Mechanic's quest");

        AddQuest(sessionId, mechanicQuest, QuestStatusEnum.Started);

        Assert.That(
            _questHelper.GetClientQuests(sessionId).Single(q => q.Id == craftQuest).SptStatus,
            Is.EqualTo(QuestStatusEnum.AvailableForStart)
        );
    }

    [TestCase("656f0f98d80a697f855d34b1", "69c26c07683c9831020018c7", "69c27158e350f01390049e77", QuestStatusEnum.Started)]
    [TestCase("5a7c2eca46aef81a7ca2145d", "6a880f5d9438980c42076efe", "6a88270efbd24b6243010e6d", QuestStatusEnum.Started)]
    [TestCase("5a7c2eca46aef81a7ca2145d", "6a88270efbd24b6243010e6d", "6a8814d20d25ca7b2908e13e", QuestStatusEnum.AvailableForStart)]
    public void GetClientQuests_UnlockedQuest_StartsOnlyWhenConfigured(
        string trader,
        string prerequisite,
        string quest,
        QuestStatusEnum expected
    )
    {
        var sessionId = AddProfile(new MongoId(prerequisite));
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.TradersInfo![new MongoId(trader)] = new TraderInfo
        {
            LoyaltyLevel = 1,
            Standing = 0,
            Unlocked = true,
        };

        Assert.That(_questHelper.GetClientQuests(sessionId).Single(q => q.Id == new MongoId(quest)).SptStatus, Is.EqualTo(expected));
    }

    // Breathing Room, Security and the evidence container task ship without start conditions, live still asks for these quests
    [TestCase("6864fcef9809a149400dd2ee", "686404d348e7bb4146002cac")]
    [TestCase("626148334149f1149b5b12ca", "68f4d992fa1bcd70ee0f4ecb")]
    [TestCase("692d64d15848ea322008ffd1", "67bdeeee884b40ea9d08b5c4")]
    public void GetClientQuests_HiddenGate_OpensAfterThePrerequisiteQuest(string questId, string prerequisiteId)
    {
        var quest = new MongoId(questId);

        Assert.That(_questHelper.GetClientQuests(AddProfile()).Any(q => q.Id == quest), Is.False, "without");
        Assert.That(_questHelper.GetClientQuests(AddProfile(new MongoId(prerequisiteId))).Any(q => q.Id == quest), Is.True, "with");
    }

    [TestCase("678f6bd1e8d46e40ff021605", "678f9df57252f8f0ae02f2d6", 1500)]
    [TestCase("678fa2fe2e048957490ce617", "679cdd71af268e67ff086be8", 8100)]
    [TestCase("679cdd71af268e67ff086be8", "679cdee4ce3a208fee0ad657", 1500)]
    [TestCase("690936935d66e27c220e8feb", "6909376bc319f8808c038095", 172800)]
    public void CompleteQuest_NextTaskHasATimer_StartsItsWait(string taskId, string nextTaskId, int wait)
    {
        var sessionId = AddProfile();
        AddQuest(sessionId, new MongoId(taskId), QuestStatusEnum.AvailableForFinish);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Bonuses = [];
        pmc.RepeatableQuests = [];
        pmc.Achievements = [];

        _questHelper.CompleteQuest(pmc, new CompleteQuestRequestData { QuestId = new MongoId(taskId) }, sessionId);

        var next = pmc.Quests!.Single(quest => quest.QId == new MongoId(nextTaskId));
        Assert.That(next.Status, Is.EqualTo(QuestStatusEnum.AvailableAfter));
        Assert.That(next.AvailableAfter, Is.EqualTo(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + wait).Within(30));
    }

    [TestCase("6745fae369a58fceba10343d", "6745fcded0fbbc74ca0f721d", 43200)]
    [TestCase("6745fae369a58fceba10343d", "673f6027352b4da8e00322d2", 43200)]
    public void GetClientQuests_HiddenGateWithADelay_OpensOnceTheWaitIsOver(string questId, string prerequisiteId, int wait)
    {
        var sessionId = AddProfile(QuestTpl.A_HELPING_HAND, new MongoId(prerequisiteId));
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.TradersInfo![Traders.SKIER] = new TraderInfo
        {
            LoyaltyLevel = 1,
            Standing = 0,
            Unlocked = true,
        };
        var finished = pmc.Quests!.Single(quest => quest.QId == new MongoId(prerequisiteId));

        Assert.That(ListedAfter(wait - 60), Is.False, "a minute early");
        Assert.That(ListedAfter(wait + 60), Is.True, "a minute later");

        bool ListedAfter(int seconds)
        {
            finished.StatusTimers[QuestStatusEnum.Success] = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - seconds;

            return _questHelper.GetClientQuests(sessionId).Any(quest => quest.Id == new MongoId(questId));
        }
    }

    [Test]
    public void GetClientQuests_HotWheelsFailed_OffersTheOtherBtrRouteInOrder()
    {
        MongoId[] route =
        [
            new("673f5a4976553f78350bdac1"),
            new("673f6027352b4da8e00322d2"),
            new("673f629c5b555b53460cf827"),
            new("6740a02a69a58fceba0ff399"),
            new("6740b60c60a98cad1b0e0aa0"),
            new("674492b6909d2013670a347a"),
            new("6744a4717e3818d5bb0680bb"),
            new("6744a9dfef61d56e020b5c4a"),
            new("6744ab1def61d56e020b5c56"),
            new("6744aca8d3346c216702c583"),
            new("6745cbee909d2013670a4a55"),
        ];
        var sessionId = AddProfile(QuestTpl.A_HELPING_HAND);
        var traders = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!.TradersInfo!;
        foreach (var trader in new[] { Traders.BTR, Traders.RAGMAN })
        {
            traders[trader] = new TraderInfo
            {
                LoyaltyLevel = 1,
                Standing = 0,
                Unlocked = true,
            };
        }

        AddQuest(sessionId, QuestTpl.HOT_WHEELS, QuestStatusEnum.Fail);
        for (var step = 0; step < route.Length; step++)
        {
            var offered = _questHelper.GetClientQuests(sessionId).Select(quest => quest.Id).ToHashSet();

            Assert.That(offered, Does.Contain(route[step]));
            Assert.That(step + 1 < route.Length && offered.Contains(route[step + 1]), Is.False, $"step {step + 1} came early");
            AddQuest(sessionId, route[step], QuestStatusEnum.Success);
        }
    }

    [TestCase(QuestStatusEnum.Started, false)]
    [TestCase(QuestStatusEnum.Success, true)]
    public void GetClientQuests_SecondMakeAmendsDone_StartsTheLastLightkeeperChecks(QuestStatusEnum makeAmends, bool started)
    {
        string[] earlierChecks =
        [
            "68fc08a688ef1cb18e0ca60f",
            "68f2e289eb1fc89c530d1e35",
            "68f4d99acae3aff9900d2144",
            "68fc089d55f505875901b8bf",
        ];
        string[] lastChecks =
        [
            "68fc08e1ef27fb1d220085e0",
            "68f2e29b14d336a214013a78",
            "68f4d9b3f334bd6cdc0c5a15",
            "68fc08dc7cbd2b92350f804d",
            "69bae6f648e354755f08a0ec",
        ];
        var sessionId = AddProfile();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.TradersInfo![Traders.LIGHTHOUSEKEEPER] = new TraderInfo
        {
            LoyaltyLevel = 1,
            Standing = 0.02,
            Unlocked = false,
        };
        AddQuest(sessionId, new MongoId("6391d912f8e5dd32bf4e3ab2"), makeAmends);
        foreach (var check in earlierChecks)
        {
            AddQuest(sessionId, new MongoId(check), started ? QuestStatusEnum.Fail : QuestStatusEnum.Started);
        }

        _questHelper.GetClientQuests(sessionId);

        Assert.That(
            lastChecks.Select(check => pmc.GetQuestStatus(new MongoId(check))),
            Has.All.EqualTo(started ? QuestStatusEnum.Started : QuestStatusEnum.Locked)
        );
    }

    [TestCase("Bear", true)]
    [TestCase("Usec", false)]
    public void GetClientQuests_Insomnia_IsOfferedToBearsOnly(string side, bool listed)
    {
        // Insomnia and Counteraction are one quest slot, Peacekeeper gives Bears the first and Usecs the second
        var insomnia = new MongoId("5c0bd01e86f7747cdd799e56");
        var counteraction = new MongoId("6179b5eabca27a099552e052");
        var sessionId = AddProfile();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Info!.Side = side;
        pmc.TradersInfo![Traders.PEACEKEEPER] = new TraderInfo
        {
            LoyaltyLevel = 4,
            Standing = 0,
            Unlocked = true,
        };
        var group = DI.GetInstance()
            .GetService<SPTarkov.Server.Core.Models.Spt.Tables.TemplateTable>()
            .VariableGroups.First(entry => entry.Id == "6a5ba4c57cbb93b629051591");
        foreach (var member in group.Variables.Take(3))
        {
            pmc.Variables![member] = 1;
        }

        var quests = _questHelper.GetClientQuests(sessionId).Select(q => q.Id).ToHashSet();

        Assert.That(quests.Contains(insomnia), Is.EqualTo(listed));
        Assert.That(quests.Contains(counteraction), Is.EqualTo(!listed));
    }

    [TestCase("6ac4c42976842fabb501d5b8", "6ac4c726a3ea5ab42a074d3a")]
    [TestCase("6752f6d83038f7df520c83e8", "673f348dd3346c21670217e7")]
    [TestCase("5edab4b1218d181e29451435", "5edac34d0bb72a50635c2bfa")]
    [TestCase("697878057aa1273126030fb0", "69788d4e963f08d9140bce19")]
    [TestCase("683425dd8f5b18d29a05d9d1", "6834254f2f0e2a7eb90b62ef")]
    public void StartQuestsStartedWith_PartnerAccepted_StartsTheQuest(string accepted, string expected)
    {
        DI.GetInstance().GetService<SeasonalEventService>().ForceSeasonalEvent(SeasonalEventType.Scourge);
        var sessionId = AddProfile();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        AddQuest(sessionId, new MongoId(accepted), QuestStatusEnum.Started);

        var started = DI.GetInstance().GetService<StoryProgressHelper>().StartQuestsStartedWith(pmc, new MongoId(accepted));

        Assert.That(started.Single().Id, Is.EqualTo(new MongoId(expected)));
        Assert.That(started.Single().Status, Is.EqualTo(QuestStatusEnum.Started));
        Assert.That(pmc.GetQuestStatus(new MongoId(expected)), Is.EqualTo(QuestStatusEnum.Started));
        Assert.That(
            _questHelper
                .GetNewlyAccessibleQuestsWhenStartingQuest(new MongoId(accepted), sessionId)
                .Any(q => q.Id == new MongoId(expected)),
            Is.False
        );
    }

    [Test]
    public void StartQuestsStartedWith_ChemicalPartFour_StartsBothBranches()
    {
        var chemicalFour = new MongoId("597a0f5686f774273b74f676");
        var sessionId = AddProfile();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        AddQuest(sessionId, chemicalFour, QuestStatusEnum.Started);

        var started = DI.GetInstance().GetService<StoryProgressHelper>().StartQuestsStartedWith(pmc, chemicalFour);

        Assert.That(
            started.Select(quest => quest.Id),
            Is.EquivalentTo(new[] { new MongoId("597a171586f77405ba6887d3"), new MongoId("597a160786f77477531d39d2") })
        );
    }

    [TestCase("597a0f5686f774273b74f676", "597a171586f77405ba6887d3", false)]
    [TestCase("683425dd8f5b18d29a05d9d1", "6834254f2f0e2a7eb90b62ef", false)]
    [TestCase("5edab4b1218d181e29451435", "5edac34d0bb72a50635c2bfa", true)]
    public void GetClientQuests_PartnerAlreadyFinished_StartsUnlessFailConditionMet(string partner, string questId, bool expected)
    {
        var quest = _questHelper.GetClientQuests(AddProfile(new MongoId(partner))).SingleOrDefault(q => q.Id == new MongoId(questId));

        Assert.That(quest?.SptStatus == QuestStatusEnum.Started, Is.EqualTo(expected));
    }

    [TestCase(60, false)]
    [TestCase(21600, true)]
    public void GetClientQuests_RouteDeviation_OfferedSixHoursAfterTheHigherTheyFly(int secondsAgo, bool offered)
    {
        var theHigherTheyFly = new MongoId("6745fae369a58fceba10343d");
        var routeDeviation = new MongoId("674600a366e6a521aa05eb66");
        var sessionId = AddProfile();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Info!.Level = 40;
        pmc.TradersInfo![Traders.SKIER] = new TraderInfo
        {
            LoyaltyLevel = 4,
            Standing = 1,
            Unlocked = true,
        };
        pmc.Quests!.Add(
            new QuestStatus
            {
                QId = theHigherTheyFly,
                StartTime = 0,
                Status = QuestStatusEnum.Success,
                StatusTimers = new Dictionary<QuestStatusEnum, double>
                {
                    { QuestStatusEnum.Success, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - secondsAgo },
                },
            }
        );

        Assert.That(_questHelper.GetClientQuests(sessionId).Any(q => q.Id == routeDeviation), Is.EqualTo(offered));
    }

    [Test]
    public void GetClientQuests_Doxed_HiddenUntilSideHustleIsAccepted()
    {
        DI.GetInstance().GetService<SeasonalEventService>().ForceSeasonalEvent(SeasonalEventType.Scourge);
        var sessionId = AddProfile();

        Assert.That(_questHelper.GetClientQuests(sessionId).Any(q => q.Id == Doxed), Is.False, "before");

        AddQuest(sessionId, SideHustle, QuestStatusEnum.Started);
        var doxed = _questHelper.GetClientQuests(sessionId).SingleOrDefault(q => q.Id == Doxed);

        Assert.That(doxed?.SptStatus, Is.EqualTo(QuestStatusEnum.Started), "after");
    }

    [Test]
    public void GetClientQuests_NextTaskWaitsForDialogue_KeepsTheChapterRunning()
    {
        // Blue Fire's hacking device task also needs Mechanic's dialogue variable 6a04f439 at 2
        var sessionId = AddProfile(new MongoId("67b892b338076c36e50abfb5"), new MongoId("67b892b4884d39aaea04ef26"));
        AddQuest(sessionId, BlueFireChapter, QuestStatusEnum.Started);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;

        _questHelper.GetClientQuests(sessionId);
        Assert.That(pmc.GetQuestStatus(BlueFireChapter), Is.EqualTo(QuestStatusEnum.Started), "before the dialogue");

        pmc.Variables![new MongoId("6a04f439a20c93e80120d5c9")] = 2;
        _questHelper.GetClientQuests(sessionId);
        Assert.That(pmc.GetQuestStatus(new MongoId("67b892b6b4c09aae5309c275")), Is.EqualTo(QuestStatusEnum.Started), "after the dialogue");
    }

    [Test]
    public void GetClientQuests_NextTaskOnUnlockTimer_KeepsTheChapterRunning()
    {
        // The Labyrinth's BEAR squad task unlocks 16 hours after the first task
        var sessionId = AddProfile();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var task in new[] { "68e3a3bc02661eb2d30ce389", "68e4cf5136a9240a3704e777" })
        {
            pmc.Quests!.Add(
                new QuestStatus
                {
                    QId = new MongoId(task),
                    StartTime = now,
                    Status = QuestStatusEnum.Success,
                    StatusTimers = new Dictionary<QuestStatusEnum, double> { { QuestStatusEnum.Success, now } },
                }
            );
        }

        AddQuest(sessionId, LabyrinthChapter, QuestStatusEnum.Started);

        _questHelper.GetClientQuests(sessionId);

        Assert.That(pmc.GetQuestStatus(LabyrinthChapter), Is.EqualTo(QuestStatusEnum.Started));
    }

    [Test]
    public void GetClientQuests_NextTaskWaitsForHiddenStep_KeepsTheChapterRunning()
    {
        // Boreas #7 starts once the hidden transport step finishes, which happens after both transport branches
        var boreas = new MongoId("69d38381cea4b428690ea1d9");
        var sessionId = AddProfile(
            new MongoId("69a05d3ae6778aebac085ca5"),
            new MongoId("69a9bc08babf5c053607fef7"),
            new MongoId("69aaecdf174ff467ef0acc38"),
            new MongoId("69aafbfa47e01d12cc087d0f"),
            new MongoId("69b04c7ff4183ed66406e50c"),
            new MongoId("69b052349776545e5a02076a"),
            new MongoId("69f051ae0a5238af8b00e11c"),
            new MongoId("69b2c6beb8ae58006c084f73")
        );
        AddQuest(sessionId, boreas, QuestStatusEnum.Started);
        AddQuest(sessionId, new MongoId("69b04f2f4ec955a5f40828a3"), QuestStatusEnum.Started);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Variables![new MongoId("69b297fd9fd8730942edc1f7")] = 1;

        _questHelper.GetClientQuests(sessionId);

        Assert.That(pmc.GetQuestStatus(boreas), Is.EqualTo(QuestStatusEnum.Started));
    }

    [Test]
    public void GetClientQuests_TicketHiddenCaseStepStillRunning_KeepsTheChapterRunning()
    {
        var sessionId = AddProfile(TicketTasksUpToTheCase.Select(id => new MongoId(id)).ToArray());
        AddQuest(sessionId, TicketChapter, QuestStatusEnum.Started);
        AddQuest(sessionId, new MongoId("690b65b50bb26b80c40db801"), QuestStatusEnum.Started);

        _questHelper.GetClientQuests(sessionId);

        Assert.That(
            _saveServer.GetProfile(sessionId).CharacterData!.PmcData!.GetQuestStatus(TicketChapter),
            Is.EqualTo(QuestStatusEnum.Started)
        );
    }

    [Test]
    public void RepairStoryChapters_TicketClosedDuringTheHiddenCaseStep_ReopensIt()
    {
        var sessionId = AddProfile(TicketTasksUpToTheCase.Select(id => new MongoId(id)).ToArray());
        AddQuest(sessionId, TicketChapter, QuestStatusEnum.Success);
        AddQuest(sessionId, new MongoId("690b65b50bb26b80c40db801"), QuestStatusEnum.Success);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;

        _repairStoryChapters.Repair(pmc);

        Assert.That(pmc.GetQuestStatus(TicketChapter), Is.EqualTo(QuestStatusEnum.Started));
    }

    [Test]
    public void CompleteQuest_BlueFireFragmentKept_FailsTheRunningHandOver()
    {
        var sessionId = AddProfile(new MongoId("67b892b338076c36e50abfb5"), new MongoId("67b892b4884d39aaea04ef26"), BlueFireTalk);
        AddQuest(sessionId, BlueFireChapter, QuestStatusEnum.Started);
        AddQuest(sessionId, BlueFireSell, QuestStatusEnum.Started);
        AddQuest(sessionId, BlueFireKeep, QuestStatusEnum.AvailableForFinish);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Bonuses = [];
        pmc.RepeatableQuests = [];
        pmc.Achievements = [];
        pmc.Inventory = new BotBaseInventory { Items = [] };

        _questHelper.CompleteQuest(pmc, new CompleteQuestRequestData { QuestId = BlueFireKeep }, sessionId);

        Assert.That(pmc.GetQuestStatus(BlueFireSell), Is.EqualTo(QuestStatusEnum.Fail));
    }

    [Test]
    public void CompleteQuest_Hangover_UnlocksIcebreaker()
    {
        var hangover = new MongoId("69c2a2d004de49c8f0055a3d");
        var sessionId = AddProfile();
        AddQuest(sessionId, hangover, QuestStatusEnum.AvailableForFinish);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Bonuses = [];
        pmc.RepeatableQuests = [];
        pmc.Achievements = [];

        _questHelper.CompleteQuest(pmc, new CompleteQuestRequestData { QuestId = hangover }, sessionId);

        Assert.That(pmc.UnlockedLocations, Does.Contain("Icebreaker"));
    }

    [TestCase(true, QuestStatusEnum.AvailableForStart)]
    [TestCase(false, null)]
    public void GetClientQuests_UnheardWaitForElektronik_OffersTheTechFilesTaskOnlyWhenKermanIsUnlocked(
        bool kermanUnlocked,
        QuestStatusEnum? expected
    )
    {
        // The wait ends when the tech files task starts, and Elektronik's line only shows while that task is on offer
        var techFiles = new MongoId("67ced01a39a6a1807f093ec5");
        var sessionId = AddProfile(
            new MongoId("67ced00eceefc356a10fd405"),
            new MongoId("67ced00fd47d32692302aca6"),
            new MongoId("67ced012152372f12708b7b6"),
            new MongoId("68ec64b49012da9779025825"),
            new MongoId("67ced014c43709665f0fbe46"),
            new MongoId("67ced0157844ea90d80fd6a5"),
            new MongoId("67ced017029b9dbe190f3c77"),
            new MongoId("67ced018d1e611aa410235e5")
        );
        AddQuest(sessionId, new MongoId("6900927ab7d28358f80b9421"), QuestStatusEnum.Started);
        AddQuest(sessionId, new MongoId("68ee523e54da3fa9aa01af75"), QuestStatusEnum.Started);
        _saveServer.GetProfile(sessionId).CharacterData!.PmcData!.TradersInfo![Traders.KERMAN] = new TraderInfo
        {
            LoyaltyLevel = 1,
            Standing = 0.2,
            Unlocked = kermanUnlocked,
        };

        var shown = _questHelper.GetClientQuests(sessionId).SingleOrDefault(q => q.Id == techFiles);

        Assert.That(shown?.SptStatus, Is.EqualTo(expected));
    }

    [TestCase(QuestStatusEnum.Locked, false)]
    [TestCase(QuestStatusEnum.Started, true)]
    [TestCase(QuestStatusEnum.Success, false)]
    public void GetClientQuests_LightkeepersDocument_OffersMechanicsMessageWhileThePlayerLooksForIt(QuestStatusEnum search, bool offered)
    {
        var batya = new MongoId("68da36cf7cff54fc6109874a");
        var message = new MongoId("69125a515cc634a9240dbf98");
        var sessionId = AddProfile();
        AddQuest(sessionId, batya, QuestStatusEnum.Started);
        AddQuest(sessionId, new MongoId("68caba4119f13a8d1b0ad3ac"), search);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.TradersInfo![Traders.MECHANIC] = new TraderInfo
        {
            LoyaltyLevel = 1,
            Standing = 0,
            Unlocked = true,
        };

        var shown = _questHelper.GetClientQuests(sessionId).SingleOrDefault(q => q.Id == message);

        Assert.That(shown?.SptStatus, Is.EqualTo(offered ? QuestStatusEnum.AvailableForStart : (QuestStatusEnum?)null));
        Assert.That(pmc.Quests!.Any(quest => quest.QId == message), Is.False);
        Assert.That(pmc.GetQuestStatus(batya) == QuestStatusEnum.Success, Is.EqualTo(search == QuestStatusEnum.Success));
    }

    [TestCase("5ae448a386f7744d3730fff0", false)]
    [TestCase("596a204686f774576d4c95de", false)]
    [TestCase("67a09761e720611a6a01f288", true)]
    [TestCase("625d6ff5ddc94657c21a1625", true)]
    public void GetClientQuests_WithheldQuestTheProfileHolds_ListsOnlyQuestsThatAreNotRetired(string questId, bool listed)
    {
        var sessionId = AddProfile();
        AddQuest(sessionId, new MongoId(questId), QuestStatusEnum.Started);

        var shown = _questHelper.GetClientQuests(sessionId).Any(q => q.Id == new MongoId(questId));

        Assert.That(shown, Is.EqualTo(listed));
    }

    [Test]
    public void GetClientQuests_PunisherSixDone_DoesNotOfferMallCop()
    {
        var sessionId = AddProfile(new MongoId("59ca2eb686f77445a80ed049"));

        var shown = _questHelper.GetClientQuests(sessionId).Any(q => q.Id == new MongoId("64e7b99017ab941a6f7bf9d7"));

        Assert.That(shown, Is.False);
    }

    [TestCase(19700, QuestStatusEnum.Started, false)]
    [TestCase(19900, QuestStatusEnum.Started, true)]
    [TestCase(19900, QuestStatusEnum.Success, false)]
    public void GetClientQuests_UnheardWaitForElektronik_OffersMechanicsTaskOnceTheWaitRunsOut(
        int secondsWaited,
        QuestStatusEnum waitStatus,
        bool offered
    )
    {
        // The wait succeeds when the player takes Elektronik's task, which rules Mechanic's out
        var flashDriveTask = new MongoId("67ced018d1e611aa410235e5");
        var sessionId = AddProfile(new MongoId("67ced017029b9dbe190f3c77"), flashDriveTask);
        AddQuest(sessionId, new MongoId("6900927ab7d28358f80b9421"), QuestStatusEnum.Started);
        AddQuest(sessionId, new MongoId("68ee523e54da3fa9aa01af75"), waitStatus);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.TradersInfo![Traders.MECHANIC] = new TraderInfo
        {
            LoyaltyLevel = 1,
            Standing = 0,
            Unlocked = true,
        };
        pmc.Quests!.Single(q => q.QId == flashDriveTask).StatusTimers![QuestStatusEnum.Success] =
            DateTimeOffset.UtcNow.ToUnixTimeSeconds() - secondsWaited;

        var shown = _questHelper.GetClientQuests(sessionId).SingleOrDefault(q => q.Id == new MongoId("68ee528e14656881d50657bf"));

        Assert.That(shown?.SptStatus, Is.EqualTo(offered ? QuestStatusEnum.AvailableForStart : (QuestStatusEnum?)null));
    }

    [TestCase("68e784b7fa3f1fa3770094ba", new[] { "67b892b338076c36e50abfb5", "67b892b4884d39aaea04ef26" }, null)]
    [TestCase(
        "6903d779fdfc4078740a4bd0",
        new[]
        {
            "68e79a92aded99fd1a06023c",
            "68588ec88b0cb7b6f80f9339",
            "68588eca1d2ea426e9085c29",
            "68588ecc10ea119db4095de7",
            "68588ed156fb54c7e00e4318",
            "68588ed2b2a45312020df028",
            "68588ed4257202ddee073e07",
            "68588ed5c7a9b3b530005ec8",
            "68588ed9f981006b1e0a7718",
            "690413d50750895a590a3bbd",
            "68588edb1dbd9790be0f5ee9",
            "6914d59b1bd36f988e0d95bc",
            "68588edc157cc3165608f2b7",
        },
        null
    )]
    [TestCase(
        "6900927ab7d28358f80b9421",
        new[]
        {
            "67ced00eceefc356a10fd405",
            "67ced00fd47d32692302aca6",
            "67ced012152372f12708b7b6",
            "68ec64b49012da9779025825",
            "67ced014c43709665f0fbe46",
            "67ced0157844ea90d80fd6a5",
            "67ced017029b9dbe190f3c77",
            "67ced018d1e611aa410235e5",
        },
        "68ee523e54da3fa9aa01af75"
    )]
    [TestCase(
        "69d38381cea4b428690ea1d9",
        new[]
        {
            "69a05d3ae6778aebac085ca5",
            "69a9bc08babf5c053607fef7",
            "69aaecdf174ff467ef0acc38",
            "69aafbfa47e01d12cc087d0f",
            "69b04c7ff4183ed66406e50c",
            "69b052349776545e5a02076a",
            "69f051ae0a5238af8b00e11c",
            "69b2c6beb8ae58006c084f73",
        },
        "69b04f2f4ec955a5f40828a3"
    )]
    public void RepairStoryChapters_ChapterClosedWhileATaskWasComing_ReopensIt(string chapter, string[] done, string? running)
    {
        // Blue Fire waiting on Mechanic's dialogue, They Are Already Here on the specs dialogue, The Unheard on the wait
        // for Elektronik and Boreas on the hidden transport step
        var sessionId = AddProfile(done.Select(id => new MongoId(id)).ToArray());
        AddQuest(sessionId, new MongoId(chapter), QuestStatusEnum.Success);
        if (running is not null)
        {
            AddQuest(sessionId, new MongoId(running), QuestStatusEnum.Started);
        }

        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Variables![new MongoId("69b297fd9fd8730942edc1f7")] = 1;

        _repairStoryChapters.Repair(pmc);

        Assert.That(pmc.GetQuestStatus(new MongoId(chapter)), Is.EqualTo(QuestStatusEnum.Started));
    }

    [Test]
    public void RepairStoryChapters_ChapterClosedDuringAnUnlockTimer_ReopensIt()
    {
        var sessionId = AddProfile();
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var task in new[] { "68e3a3bc02661eb2d30ce389", "68e4cf5136a9240a3704e777" })
        {
            pmc.Quests!.Add(
                new QuestStatus
                {
                    QId = new MongoId(task),
                    StartTime = now,
                    Status = QuestStatusEnum.Success,
                    StatusTimers = new Dictionary<QuestStatusEnum, double> { { QuestStatusEnum.Success, now } },
                }
            );
        }

        AddQuest(sessionId, LabyrinthChapter, QuestStatusEnum.Success);

        _repairStoryChapters.Repair(pmc);

        Assert.That(pmc.GetQuestStatus(LabyrinthChapter), Is.EqualTo(QuestStatusEnum.Started));
    }

    [TestCase("69baaaae8f45d6b3fa020ade", false, false)]
    [TestCase("69bbfae89ce356593c0e2f35", false, false)]
    [TestCase("69c151fd9c9149a8dd01a29a", true, false)]
    [TestCase("69baaaae8f45d6b3fa020ade", false, true)]
    [TestCase("69bbfae89ce356593c0e2f35", false, true)]
    [TestCase("69c151fd9c9149a8dd01a29a", true, true)]
    public void BoreasBtrTasksDone_MainTaskStillRunning_KeepsTheChapterOpen(string running, bool bothDone, bool closedByOlderBuild)
    {
        // The BTR driver's side quests finish the last two tasks of the list long before the story ends
        var sessionId = AddProfile(new MongoId("69ba8cd91c440c14bb09a955"), new MongoId("6a05dfd31681410e9e0b9afc"));
        AddQuest(sessionId, BoreasChapter, closedByOlderBuild ? QuestStatusEnum.Success : QuestStatusEnum.Started);
        AddQuest(sessionId, new MongoId(running), QuestStatusEnum.Started);
        if (bothDone)
        {
            AddQuest(sessionId, new MongoId("6a05e47ec8c57a62940cd74a"), QuestStatusEnum.Success);
        }

        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;

        _repairStoryChapters.Repair(pmc);
        _questHelper.GetClientQuests(sessionId);

        Assert.That(pmc.GetQuestStatus(BoreasChapter), Is.EqualTo(QuestStatusEnum.Started));
    }

    [TestCase("67b892ba0e9aad30720bfc56", "67b892b832f50fb7ec084426")]
    [TestCase("68cd7d6d9510d63fdb05a76a", "679cdee4ce3a208fee0ad657")]
    public void RepairStoryChapters_AlternativeLeftRunning_FailsIt(string chosen, string alternative)
    {
        // Keeping Blue Fire's fragment or Falling Skies' armored case fails the hand over
        var sessionId = AddProfile(new MongoId(chosen));
        AddQuest(sessionId, new MongoId(alternative), QuestStatusEnum.Started);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;

        _repairStoryChapters.Repair(pmc);

        Assert.That(pmc.GetQuestStatus(new MongoId(alternative)), Is.EqualTo(QuestStatusEnum.Fail));
    }

    [Test]
    public void RepairStoryChapters_FinishedChaptersLiveLeavesAsTheyAre_StayUntouched()
    {
        // Tour ends with the escape task still running, Falling Skies' dollar collection runs during the SUV task and
        // They Are Already Here's specs task fails once the dialogue variable passes it
        var tour = new MongoId("68cbd33676fe74b1e80bfd91");
        var theyAreAlreadyHere = new MongoId("6903d779fdfc4078740a4bd0");
        var suvTask = new MongoId("678f6bd1e8d46e40ff021605");
        var escapeTask = new MongoId("69029e0aede95b6cf90c04f7");
        var sessionId = AddProfile(
            new MongoId("68c6a8551dfbf3fb78018562"),
            new MongoId("678fa1463977eb69290a3a06"),
            new MongoId("68588edc157cc3165608f2b7")
        );
        AddQuest(sessionId, tour, QuestStatusEnum.Success);
        AddQuest(sessionId, escapeTask, QuestStatusEnum.Started);
        AddQuest(sessionId, suvTask, QuestStatusEnum.Started);
        AddQuest(sessionId, theyAreAlreadyHere, QuestStatusEnum.Success);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.Variables![new MongoId("68ebbae7ddc4efdeedfdd875")] = 2;
        var before = pmc.Quests!.ToDictionary(q => q.QId, q => q.Status);

        _repairStoryChapters.Repair(pmc);

        Assert.That(pmc.Quests!.Where(q => before[q.QId] != q.Status).Select(q => q.QId), Is.Empty);
    }

    [TestCase("690b65b50bb26b80c40db801")]
    [TestCase("68e1a9e8ac971c444c06fad7")]
    public void GetClientQuests_TicketCaseRoute_StartsTheUnlockAndMechanicTasks(string route)
    {
        // Lightkeeper's hidden step after handing the case over, or talking to Kerman after keeping it
        var sessionId = AddProfile(new MongoId(route));
        AddQuest(sessionId, TicketChapter, QuestStatusEnum.Started);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;

        _questHelper.GetClientQuests(sessionId);

        Assert.That(pmc.GetQuestStatus(new MongoId("68e2d8d52a2449612b06ac9b")), Is.EqualTo(QuestStatusEnum.Started), "unlock the case");
        Assert.That(pmc.GetQuestStatus(new MongoId("67bc801c7801bf5c41017b6d")), Is.EqualTo(QuestStatusEnum.Started), "ask Mechanic");
    }

    [TestCase(3.9, false)]
    [TestCase(4.0, true)]
    public void GetClientQuests_TicketFenceAssignment_NeedsTheTalkAndFenceStanding(double standing, bool started)
    {
        var fenceAssignment = new MongoId("67bdf2cecf0cc29475092199");
        var sessionId = AddProfile(new MongoId("68ea9b0b8bfb4ae0aa04ddf9"));
        AddQuest(sessionId, TicketChapter, QuestStatusEnum.Started);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.TradersInfo![Traders.FENCE] = new TraderInfo
        {
            LoyaltyLevel = 1,
            Standing = standing,
            Unlocked = true,
        };

        _questHelper.GetClientQuests(sessionId);

        Assert.That(pmc.GetQuestStatus(fenceAssignment) == QuestStatusEnum.Started, Is.EqualTo(started));
    }

    [TestCase(false, true)]
    [TestCase(true, false)]
    public void GetClientQuests_TicketIntelligenceCenterTask_OnlyWhileTheCenterIsUnbuilt(bool built, bool started)
    {
        // Given once Falling Skies ends with the armored case handed over
        var intelligenceTask = new MongoId("68e19fee596a40531902e73c");
        var sessionId = AddProfile(new MongoId("68cbcdc4c964ab83cc0c928e"), new MongoId("679cdee4ce3a208fee0ad657"));
        AddQuest(sessionId, TicketChapter, QuestStatusEnum.Started);
        var pmc = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.TradersInfo![Traders.KERMAN] = new TraderInfo
        {
            LoyaltyLevel = 1,
            Standing = 0,
            Unlocked = true,
        };
        pmc.Hideout = new Hideout { Areas = [new BotHideoutArea { Type = HideoutAreas.IntelligenceCenter, Level = built ? 1 : 0 }] };

        _questHelper.GetClientQuests(sessionId);

        Assert.That(pmc.GetQuestStatus(intelligenceTask) == QuestStatusEnum.Started, Is.EqualTo(started));
    }

    private static readonly MongoId TicketChapter = new("68da33fe00868edcb6025ac4");
    private static readonly string[] TicketTasksUpToTheCase =
    [
        "68d82d29d34befa7d30b8771",
        "68d922a310451b42200b33bf",
        "67bc646c6e34475fea09d2a5",
        "67bc6acd21692c74e700bc66",
        "68f4de9df50153689f033320",
        "67bc79321d99d6ebe5014b5a",
        "67bc798e612537def10eac17",
        "67bc7abc7801bf5c41017b68",
        "68dac755bf449210f60f0e6e",
    ];

    private MongoId AddProfile(params MongoId[] completed)
    {
        var sessionId = new MongoId();
        var pmc = new PmcData
        {
            Info = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Info
            {
                Side = "Usec",
                Level = 5,
                GameVersion = GameEditions.STANDARD,
            },
            Quests = completed
                .Select(quest => new QuestStatus
                {
                    QId = quest,
                    StartTime = 0,
                    Status = QuestStatusEnum.Success,
                    StatusTimers = new Dictionary<QuestStatusEnum, double> { { QuestStatusEnum.Success, 0 } },
                })
                .ToList(),
            TradersInfo = new Dictionary<MongoId, TraderInfo>
            {
                {
                    PlayerTrader,
                    new TraderInfo
                    {
                        LoyaltyLevel = 1,
                        Standing = 0,
                        Unlocked = true,
                    }
                },
                {
                    Traders.PRAPOR,
                    new TraderInfo
                    {
                        LoyaltyLevel = 1,
                        Standing = 0,
                        Unlocked = true,
                    }
                },
                {
                    Traders.MECHANIC,
                    new TraderInfo
                    {
                        LoyaltyLevel = 1,
                        Standing = 0,
                        Unlocked = true,
                    }
                },
                {
                    Traders.THERAPIST,
                    new TraderInfo
                    {
                        LoyaltyLevel = 1,
                        Standing = 0,
                        Unlocked = true,
                    }
                },
            },
            Variables = [],
        };

        _saveServer.AddProfile(
            new SptProfile
            {
                ProfileInfo = new SPTarkov.Server.Core.Models.Eft.Profile.Info { ProfileId = sessionId },
                CharacterData = new Characters { PmcData = pmc },
                SptData = new Spt { TutorialCompleted = false },
            }
        );

        return sessionId;
    }

    private void AddWait(MongoId sessionId, MongoId questId, int secondsLeft)
    {
        AddQuest(sessionId, questId, QuestStatusEnum.AvailableAfter);
        var quests = _saveServer.GetProfile(sessionId).CharacterData!.PmcData!.Quests!;
        quests.Single(quest => quest.QId == questId).AvailableAfter = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + secondsLeft;
    }

    private void AddQuest(MongoId sessionId, MongoId questId, QuestStatusEnum status)
    {
        _saveServer
            .GetProfile(sessionId)
            .CharacterData!.PmcData!.Quests!.Add(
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
