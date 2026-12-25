using NUnit.Framework;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Commerce;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Helpers.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Routers;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Servers.Ws;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Cloners;
using SPTarkov.Server.Web.Models.Profiles;
using SPTarkov.Server.Web.Services;
using SPTarkov.Server.Web.Utils;

namespace UnitTests.Tests.Services;

[TestFixture]
[NonParallelizable]
public class StoryEditorServiceTests
{
    private static readonly MongoId _tour = new("68cbd33676fe74b1e80bfd91");
    private static readonly MongoId _tourFirst = new("6895bbb0e7dac53c7c08797b");
    private static readonly MongoId _ticket = new("68da33fe00868edcb6025ac4");
    private static readonly MongoId _caseKept = new("68d82af444abe9f4e6f8fbaf");
    private static readonly MongoId _batya = new("68da36cf7cff54fc6109874a");
    private static readonly MongoId _killWithoutDying = new("68d9b97c42007d9a0a0f901c");
    private static readonly MongoId _lightkeepersDocument = new("68caba4119f13a8d1b0ad3ac");
    private static readonly MongoId _boreas = new("69d38381cea4b428690ea1d9");
    private static readonly MongoId _smugglerCamps = new("69b2c6beb8ae58006c084f73");

    private SaveServer _saveServer = null!;
    private StoryEditorService _service = null!;
    private MongoId _profileId;

    private PmcData Pmc
    {
        get { return _saveServer.GetProfile(_profileId).CharacterData!.PmcData!; }
    }

    public static IEnumerable<string> RouteIds
    {
        get { return StoryRoutes.All.Where(route => route.Finisher is null).Select(route => route.Id); }
    }

    [SetUp]
    public void SetUp()
    {
        var di = DI.GetInstance();
        _saveServer = di.GetService<SaveServer>();
        _service = CreateService();
        _profileId = AddPlayer();
    }

    [TearDown]
    public void TearDown()
    {
        _saveServer.RemoveProfile(_profileId);
        File.Delete($"./user/story-undo/{_profileId}.json");
    }

    [TestCaseSource(nameof(RouteIds))]
    public async Task FinishChapter_EveryRoute_FinishesTheChapterAndCanBeUndone(string routeId)
    {
        var route = StoryRoutes.All.Single(entry => entry.Id == routeId);
        if (route.ChapterId != _tour)
        {
            AddQuest(_tourFirst, QuestStatusEnum.Success);
        }

        var before = Story();
        var result = await _service.FinishChapterAsync(_profileId, routeId);

        Assert.That(result.Done, Is.True, $"stopped after {result.LastTask}");
        Assert.That(Pmc.GetQuestStatus(route.ChapterId), Is.EqualTo(QuestStatusEnum.Success));
        Assert.That(route.Taken.Select(Pmc.GetQuestStatus), Is.All.EqualTo(QuestStatusEnum.Success));
        Assert.That(route.NotTaken.Select(Pmc.GetQuestStatus), Is.All.Not.EqualTo(QuestStatusEnum.Success));

        await _service.UndoAsync(_profileId);

        Assert.That(Story(), Is.EqualTo(before));
        Assert.That(_service.GetLastChange(_profileId), Is.Null);
    }

    // The developer profiles hold real playthroughs up to the last mission
    [TestCase("ticket-humanity", "falling-skies-hand-over", "Bear")]
    [TestCase("ticket-yourself", "falling-skies-keep", "Usec")]
    [TestCase("ticket-survived", "falling-skies-keep", null)]
    [TestCase("ticket-darkness", "falling-skies-hand-over", null)]
    public async Task FinishChapter_Ending_StopsAtTheLastMission(string routeId, string caseRouteId, string? playedSide)
    {
        var route = StoryRoutes.All.Single(entry => entry.Id == routeId);
        AddQuest(_tourFirst, QuestStatusEnum.Success);
        Pmc.TradersInfo![Traders.FENCE].Standing = 0;
        await _service.FinishChapterAsync(_profileId, caseRouteId);
        var before = Story();

        var result = await _service.FinishChapterAsync(_profileId, routeId);

        Assert.That(result.Done, Is.True, $"stopped after {result.LastTask}");
        Assert.That(Pmc.GetQuestStatus(route.Finisher!.Value), Is.EqualTo(QuestStatusEnum.Started));
        Assert.That(Pmc.GetQuestStatus(_ticket), Is.EqualTo(QuestStatusEnum.Started));
        Assert.That(Chapter(_ticket).AtLastMission, Is.True);
        Assert.That(Chapter(_ticket).Tasks.Single(task => task.Id == route.Finisher.ToString()).CanFinish, Is.False);
        Assert.That(
            Chapter(_ticket).Routes.Where(entry => entry.State == StoryRouteState.Open).Select(entry => entry.Id),
            Is.EqualTo(new[] { routeId })
        );
        if (route.MailedItem is not null)
        {
            var mailed = _saveServer.GetProfile(_profileId).DialogueRecords!.Values.SelectMany(dialogue => dialogue.Messages!);
            Assert.That(mailed.Any(message => message.Items?.Data?.Any(item => item.Template == route.MailedItem) == true), Is.True);
        }

        if (playedSide is not null)
        {
            Assert.That(ClosedTicketTasks(Pmc), Is.EquivalentTo(ClosedTicketTasks(PlayedProfile(playedSide))));
        }

        await _service.UndoAsync(_profileId);

        Assert.That(Story(), Is.EqualTo(before));
    }

    [TestCase("ticket-humanity")]
    [TestCase("ticket-yourself")]
    [TestCase("ticket-survived")]
    [TestCase("ticket-darkness")]
    public async Task FailedLastMission_IsStillLeftToThePlayer(string routeId)
    {
        var finisher = StoryRoutes.All.Single(entry => entry.Id == routeId).Finisher!.Value;
        AddQuest(_tourFirst, QuestStatusEnum.Success);
        await _service.FinishChapterAsync(_profileId, "falling-skies-hand-over");
        await _service.FinishChapterAsync(_profileId, routeId);

        Pmc.SetQuestStatus(finisher, QuestStatusEnum.FailRestartable, 1);

        var task = Chapter(_ticket).Tasks.Single(task => task.Id == finisher.ToString());
        Assert.That(Chapter(_ticket).AtLastMission, Is.True);
        Assert.That(task.State, Is.EqualTo(StoryState.Open));
        Assert.That(task.CanFinish, Is.False);
    }

    [Test]
    public async Task FinishTask_TaskThePlayerCanRetry_FinishesIt()
    {
        AddQuest(_tourFirst, QuestStatusEnum.Success);
        AddQuest(_batya, QuestStatusEnum.Started);
        AddQuest(_killWithoutDying, QuestStatusEnum.FailRestartable);
        var before = Story();

        Assert.That(Chapter(_batya).Tasks.Single(task => task.Id == _killWithoutDying.ToString()).CanFinish, Is.True);
        await _service.FinishTaskAsync(_profileId, _killWithoutDying);

        Assert.That(Pmc.GetQuestStatus(_killWithoutDying), Is.EqualTo(QuestStatusEnum.Success));
        await _service.UndoAsync(_profileId);
        Assert.That(Story(), Is.EqualTo(before));
    }

    [Test]
    public async Task FinishChapter_TaskThePlayerCanRetry_FinishesTheChapter()
    {
        AddQuest(_tourFirst, QuestStatusEnum.Success);
        AddQuest(_killWithoutDying, QuestStatusEnum.FailRestartable);

        var result = await _service.FinishChapterAsync(_profileId, "batya");

        Assert.That(result.Done, Is.True, $"stopped after {result.LastTask}");
        Assert.That(Pmc.GetQuestStatus(_killWithoutDying), Is.EqualTo(QuestStatusEnum.Success));
    }

    [Test]
    public void FinishChapter_EndingTheServerLacks_IsRefused()
    {
        var withheld = DI.GetInstance().GetService<QuestConfig>().WithheldQuests;
        var finisher = StoryRoutes.All.Single(route => route.Id == "ticket-darkness").Finisher!.Value;
        withheld.Add(finisher);
        try
        {
            Assert.That(Chapter(_ticket).Routes.Single(route => route.Id == "ticket-darkness").State, Is.EqualTo(StoryRouteState.Missing));
            Assert.That(
                async () => await _service.FinishChapterAsync(_profileId, "ticket-darkness"),
                Throws.InstanceOf<InvalidOperationException>()
            );
        }
        finally
        {
            withheld.Remove(finisher);
        }
    }

    [Test]
    public async Task KeepingTheCase_SetsTheVariableTheDialogueWouldSet()
    {
        AddQuest(_tourFirst, QuestStatusEnum.Success);

        await _service.FinishChapterAsync(_profileId, "falling-skies-keep");

        Assert.That(Pmc.Variables!.GetValueOrDefault(_caseKept), Is.EqualTo(1));
        var routes = Chapter("68cbcdc4c964ab83cc0c928e").Routes;
        Assert.That(routes.Single(route => route.Id == "falling-skies-hand-over").State, Is.EqualTo(StoryRouteState.Closed));
    }

    [Test]
    public async Task FinishTask_MovesTheChapterOnUntilItIsDone()
    {
        AddQuest(_tour, QuestStatusEnum.Started);
        AddQuest(_tourFirst, QuestStatusEnum.Started);
        var finished = 0;

        for (var next = NextTask(_tour); next is not null && finished < 30; next = NextTask(_tour))
        {
            await _service.FinishTaskAsync(_profileId, new MongoId(next.Id));
            finished++;
        }

        Assert.That(finished, Is.GreaterThan(5));
        Assert.That(Chapter(_tour).State, Is.EqualTo(StoryState.Completed));
        Assert.That(_service.GetLastChange(_profileId)!.Chapter, Is.EqualTo("Tour"));
    }

    [Test]
    public async Task FinishTask_TaskWithNotes_AddsThemInTheOrderOfTheStory()
    {
        AddQuest(_boreas, QuestStatusEnum.Started);
        AddQuest(_smugglerCamps, QuestStatusEnum.Started);
        MongoId started = new("69e6524c7848e3e41a0a386b");
        Pmc.QuestNotes![started] = true;

        await _service.FinishTaskAsync(_profileId, _smugglerCamps);

        MongoId[] expected = [started, new("69e6bcf2cf8274eb880ce1d4"), new("69e6bd0474accf8d7e0c802b")];
        Assert.That(Pmc.QuestNotes.Keys.Where(expected.Contains), Is.EqualTo(expected));

        await _service.UndoAsync(_profileId);
        Assert.That(Pmc.QuestNotes.Keys, Is.EqualTo(new[] { started }));

        await _service.FinishTaskAsync(_profileId, _smugglerCamps);
        Assert.That(Pmc.QuestNotes.Keys.Where(expected.Contains), Is.EqualTo(expected));
    }

    [Test]
    public async Task FinishTask_LockedTask_ChangesNothing()
    {
        var before = Story();
        var locked = Chapter(_ticket).Tasks.Last(task => task.State == StoryState.Locked);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.FinishTaskAsync(_profileId, new MongoId(locked.Id)));

        Assert.That(Story(), Is.EqualTo(before));
        Assert.That(_service.GetLastChange(_profileId), Is.Null);
    }

    [Test]
    public async Task Undo_RefusesOnceThePlayerMovedOn()
    {
        AddQuest(_tour, QuestStatusEnum.Started);
        AddQuest(_tourFirst, QuestStatusEnum.Started);
        await _service.FinishTaskAsync(_profileId, _tourFirst);
        var next = NextTask(_tour)!;

        Pmc.SetQuestStatus(new MongoId(next.Id), QuestStatusEnum.Success, 1);

        Assert.That(_service.GetLastChange(_profileId)!.PlayedSince, Is.True);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.UndoAsync(_profileId));
    }

    [Test]
    public void GetChapters_ReadsWithoutChangingTheProfile()
    {
        AddQuest(_tourFirst, QuestStatusEnum.Success);
        var before = Story();

        var chapters = _service.GetChapters(_profileId);

        Assert.That(chapters, Has.Count.EqualTo(10));
        Assert.That(chapters.Select(chapter => chapter.Name), Has.None.Empty);
        Assert.That(Story(), Is.EqualTo(before));
    }

    [Test]
    public void GetChapters_TaskThatOnlyShowsAMessage_IsLeftOut()
    {
        AddQuest(_batya, QuestStatusEnum.Started);
        AddQuest(_lightkeepersDocument, QuestStatusEnum.Started);

        var tasks = Chapter(_batya).Tasks.Select(task => task.Id).ToList();

        Assert.That(tasks, Does.Contain(_lightkeepersDocument.ToString()));
        Assert.That(tasks, Does.Not.Contain("69125a515cc634a9240dbf98"));
        Assert.That(NextTask(_batya)!.Id, Is.EqualTo(_lightkeepersDocument.ToString()));
    }

    private StoryChapterInfo Chapter(MongoId chapterId)
    {
        return _service.GetChapters(_profileId).Single(chapter => chapter.Id == chapterId.ToString());
    }

    private StoryTaskInfo? NextTask(MongoId chapterId)
    {
        return Chapter(chapterId).Tasks.FirstOrDefault(task => task.CanFinish);
    }

    private static PmcData PlayedProfile(string side)
    {
        return DI.GetInstance().GetService<ProfileHelper>().GetProfileTemplateForSide("SPT Developer", side)!.Character!;
    }

    private static List<string> ClosedTicketTasks(PmcData pmc)
    {
        List<string> closed = [];
        var tasks = DI.GetInstance().GetService<MainStoryChapterHelper>().ChapterTasks(_ticket);
        for (var i = 0; i < tasks.Count; i++)
        {
            var status = pmc.GetQuestStatus(tasks[i]);

            // The game finishes tasks without an objective itself once it runs
            var conditions = DI.GetInstance().GetService<TemplateTable>().Quests.GetValueOrDefault(tasks[i])?.Conditions.AvailableForFinish;
            if (conditions?.Count > 0 && status is QuestStatusEnum.Success or QuestStatusEnum.Fail)
            {
                closed.Add($"{i + 1} {status}");
            }
        }

        return closed;
    }

    // The order of the records does not matter to the game
    private string Story()
    {
        var json = DI.GetInstance().GetService<JsonUtil>();
        var quests = Pmc.Quests!.Select(quest => json.Serialize(quest)).Order();
        var variables = Pmc.Variables!.OrderBy(entry => entry.Key.ToString()).Select(entry => $"{entry.Key}={entry.Value}");
        var items = Pmc.CompletableItems!.OrderBy(entry => entry.Key.ToString()).Select(entry => $"{entry.Key}={entry.Value}");
        var notes = Pmc.QuestNotes!.OrderBy(entry => entry.Key.ToString()).Select(entry => $"{entry.Key}={entry.Value}");

        return string.Join("\n", quests.Concat(variables).Concat(items).Concat(notes));
    }

    private void AddQuest(MongoId questId, QuestStatusEnum status)
    {
        Pmc.Quests!.Add(
            new QuestStatus
            {
                QId = questId,
                StartTime = 1,
                Status = status,
                StatusTimers = new Dictionary<QuestStatusEnum, double> { { status, 1 } },
            }
        );
    }

    private static StoryEditorService CreateService()
    {
        var di = DI.GetInstance();
        var catalog = new QuestCatalogService(
            di.GetService<TemplateTable>(),
            di.GetService<TradersTable>(),
            di.GetService<ItemHelper>(),
            di.GetService<InventoryHelper>(),
            di.GetService<LocaleService>(),
            di.GetService<ImageRouterService>()
        );
        var profileEditor = new ProfileEditorService(
            di.GetService<SaveServer>(),
            di.GetService<ProfileHelper>(),
            di.GetService<SptWebSocketConnectionHandler>(),
            di.GetService<ProfileActivityService>(),
            di.GetService<NotificationSendHelper>(),
            di.GetService<QuestHelper>(),
            new QuestReachService(di.GetService<TemplateTable>(), di.GetService<QuestAvailabilityHelper>(), di.GetService<QuestConfig>()),
            di.GetService<QuestVariableHelper>(),
            di.GetService<TraderHelper>(),
            di.GetService<HideoutController>(),
            di.GetService<EventOutputHolder>(),
            di.GetService<PrestigeHelper>(),
            di.GetService<RewardHelper>(),
            di.GetService<TemplateTable>(),
            di.GetService<HideoutTable>(),
            di.GetService<GlobalTable>(),
            di.GetService<TradersTable>(),
            di.GetService<LocaleService>(),
            catalog
        );

        return new StoryEditorService(
            di.GetService<SaveServer>(),
            di.GetService<ProfileHelper>(),
            profileEditor,
            di.GetService<QuestController>(),
            di.GetService<QuestHelper>(),
            di.GetService<QuestAvailabilityHelper>(),
            di.GetService<MainStoryChapterHelper>(),
            di.GetService<NotificationSendHelper>(),
            di.GetService<MailSendService>(),
            di.GetService<EventOutputHolder>(),
            catalog,
            new StoryUndoStore(di.GetService<FileUtil>(), di.GetService<JsonUtil>()),
            di.GetService<LocaleService>(),
            di.GetService<TemplateTable>(),
            di.GetService<TimeUtil>(),
            di.GetService<JsonUtil>()
        );
    }

    private MongoId AddPlayer()
    {
        var di = DI.GetInstance();
        var profileHelper = di.GetService<ProfileHelper>();
        var template = di.GetService<ICloner>().Clone(profileHelper.GetProfileTemplateForSide("Standard", "Usec"))!;
        var profileId = new MongoId();
        var pmc = template.Character!;
        pmc.Id = profileId;
        pmc.SessionId = profileId;
        pmc.Info!.Level = 79;
        pmc.Quests = [];
        pmc.Variables = [];
        pmc.CompletableItems = [];
        pmc.QuestNotes = [];
        pmc.RepeatableQuests = [];
        pmc.Achievements ??= [];
        pmc.UnlockedInfo ??= new UnlockedInfo { UnlockedProductionRecipe = [] };
        foreach (var quest in di.GetService<TemplateTable>().Quests.Values)
        {
            pmc.TradersInfo![quest.TraderId] = new TraderInfo
            {
                LoyaltyLevel = 4,
                Standing = 6,
                Unlocked = true,
                SalesSum = 0,
            };
        }

        var sptData = profileHelper.GetDefaultSptDataObject();
        sptData.TutorialCompleted = true;
        _saveServer.AddProfile(
            new SptProfile
            {
                ProfileInfo = new SPTarkov.Server.Core.Models.Eft.Profile.Info { ProfileId = profileId, Edition = "Standard" },
                CharacterData = new Characters { PmcData = pmc, ScavData = new PmcData() },
                DialogueRecords = template.Dialogues ?? [],
                UserBuildData = template.UserBuilds,
                SptData = sptData,
                InsuranceList = [],
                TraderPurchases = [],
            }
        );

        return profileId;
    }
}
