using NUnit.Framework;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Eft.Quests;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Routers;
using SPTarkov.Server.Core.Servers;

namespace UnitTests.Tests.Controllers;

[TestFixture]
public class QuestNoteTests
{
    private static readonly MongoId Note = new("68cbcfb02cdee534ad02d212");
    private static readonly MongoId DayThirtyFiveTape = new("68889aca77aeb067290816f1");
    private static readonly MongoId EmercomLeaflet = new("68e63d4794fb983cb7098d2d");
    private static readonly MongoId BlueFire = new("68e784b7fa3f1fa3770094ba");
    private static readonly MongoId StoryTrader = new("67f7af56c117b6140af2a607");

    private QuestController _controller = default!;

    [SetUp]
    public void Setup()
    {
        _controller = DI.GetInstance().GetService<QuestController>();
    }

    [Test]
    public void AddQuestNote_NewNote_IsStoredUnread()
    {
        var (pmc, sessionId) = Profile();

        _controller.AddQuestNote(pmc, new AddQuestNoteRequest { NoteId = Note }, sessionId);

        Assert.That(pmc.QuestNotes![Note], Is.False);
    }

    [Test]
    public void AddQuestNote_NewNote_IsSentBack()
    {
        var (pmc, sessionId) = Profile();

        var output = _controller.AddQuestNote(pmc, new AddQuestNoteRequest { NoteId = Note }, sessionId);

        MongoId[] expected = [Note];
        Assert.That(output.ProfileChanges[sessionId].NewQuestNotes, Is.EqualTo(expected));
    }

    [Test]
    public void ReadQuestNote_AddedNote_IsMarkedRead()
    {
        var (pmc, sessionId) = Profile();
        _controller.AddQuestNote(pmc, new AddQuestNoteRequest { NoteId = Note }, sessionId);

        _controller.ReadQuestNote(pmc, new ReadQuestNoteRequest { NoteId = Note }, sessionId);

        Assert.That(pmc.QuestNotes![Note], Is.True);
    }

    [Test]
    public void AddQuestNote_AlreadyRead_StaysRead()
    {
        var (pmc, sessionId) = Profile();
        _controller.ReadQuestNote(pmc, new ReadQuestNoteRequest { NoteId = Note }, sessionId);

        _controller.AddQuestNote(pmc, new AddQuestNoteRequest { NoteId = Note }, sessionId);

        Assert.That(pmc.QuestNotes![Note], Is.True);
    }

    [Test]
    public void CompleteItem_TapeReadInStash_JoinsTheCollection()
    {
        var (pmc, sessionId) = Profile();

        _controller.CompleteItem(pmc, new CompleteItemRequest { CompletableItemId = DayThirtyFiveTape }, sessionId);

        Assert.That(pmc.CompletableItems![DayThirtyFiveTape], Is.True);
    }

    [TestCase(
        "68e63d4794fb983cb7098d2d",
        "68e784b7fa3f1fa3770094ba",
        "67b892b338076c36e50abfb5",
        "69094172a1314ad92d9f5907",
        "69001c0726f726610e0e3f88"
    )]
    [TestCase(
        "689b52ff147eeab4410ecd16",
        "6903d779fdfc4078740a4bd0",
        "68588ec88b0cb7b6f80f9339",
        "690941b7e110c6855b7427ff",
        "690cc11c534225d94e0b2783"
    )]
    [TestCase(
        "6877c87dd66d08f590036126",
        "6900927ab7d28358f80b9421",
        "67ced00eceefc356a10fd405",
        "690941a109e60a27085d090a",
        "6911dd02277e44fe9f0507cc"
    )]
    public void CompleteItem_ItemStartsAChapter_SendsTheChapterAndItsFirstTask(
        string item,
        string chapter,
        string task,
        string variable,
        string note
    )
    {
        var (pmc, sessionId) = ProfileWithStartedStory();

        var output = _controller.CompleteItem(pmc, new CompleteItemRequest { CompletableItemId = item }, sessionId);

        var changes = output.ProfileChanges[sessionId];
        MongoId[] expectedQuests = [new(chapter), new(task)];
        MongoId[] expectedNotes = [new(note)];
        Assert.That(changes.Quests!.Select(quest => quest.Id), Is.EquivalentTo(expectedQuests));
        Assert.That(changes.Quests!.Select(quest => quest.Status), Is.All.EqualTo(QuestStatusEnum.Started));
        Assert.That(changes.NewQuestNotes, Is.EqualTo(expectedNotes));
        Assert.That(changes.VariableValues, Is.EqualTo(new Dictionary<MongoId, int> { [variable] = 1 }));
    }

    [TestCase("68e63e8d94fb983cb7098d32")]
    [TestCase("68e63d4794fb983cb7098d2d")]
    [TestCase("689b53222c175da5bf083ba3")]
    public void CompleteItem_AnyBlueFireItem_StartsBlueFire(string item)
    {
        var (pmc, sessionId) = ProfileWithStartedStory();

        _controller.CompleteItem(pmc, new CompleteItemRequest { CompletableItemId = item }, sessionId);

        Assert.That(pmc.GetQuestStatus(BlueFire), Is.EqualTo(QuestStatusEnum.Started));
    }

    [Test]
    public void CompleteItem_ReadAgain_SendsNoQuests()
    {
        var (pmc, sessionId) = ProfileWithStartedStory();
        var request = new CompleteItemRequest { CompletableItemId = EmercomLeaflet };
        _controller.CompleteItem(pmc, request, sessionId);
        DI.GetInstance().GetService<EventOutputHolder>().ResetOutput(sessionId);

        var output = _controller.CompleteItem(pmc, request, sessionId);

        Assert.That(output.ProfileChanges[sessionId].Quests, Is.Empty);
    }

    private (PmcData Pmc, MongoId SessionId) ProfileWithStartedStory()
    {
        var (pmc, sessionId) = Profile();
        pmc.SessionId = sessionId;
        pmc.Info!.Side = "Usec";
        pmc.Info.Level = 5;
        pmc.Info.GameVersion = GameEditions.STANDARD;
        pmc.Quests = [];
        pmc.Bonuses = [];
        pmc.TradersInfo = new Dictionary<MongoId, TraderInfo>
        {
            [StoryTrader] = new()
            {
                LoyaltyLevel = 1,
                Standing = 0,
                Unlocked = true,
            },
            [Traders.MECHANIC] = new()
            {
                LoyaltyLevel = 1,
                Standing = 0,
                Unlocked = true,
            },
        };
        // Without a tutorial record the server hides the whole story
        DI.GetInstance().GetService<SaveServer>().GetProfile(sessionId).SptData = new Spt { TutorialCompleted = true };

        _controller.GetClientQuests(sessionId);
        DI.GetInstance().GetService<EventOutputHolder>().ResetOutput(sessionId);

        return (pmc, sessionId);
    }

    private static (PmcData Pmc, MongoId SessionId) Profile()
    {
        var sessionId = new MongoId();
        var pmc = new PmcData
        {
            Id = sessionId,
            Info = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Info { Experience = 0 },
        };
        DI.GetInstance()
            .GetService<SaveServer>()
            .AddProfile(
                new SptProfile
                {
                    ProfileInfo = new SPTarkov.Server.Core.Models.Eft.Profile.Info { ProfileId = sessionId },
                    CharacterData = new Characters { PmcData = pmc },
                }
            );

        return (pmc, sessionId);
    }
}
