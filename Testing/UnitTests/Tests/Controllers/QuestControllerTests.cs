using NUnit.Framework;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Quests;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Servers;

namespace UnitTests.Tests.Controllers;

[TestFixture]
public class QuestControllerTests
{
    private static readonly MongoId BogatyrsPatch = new("68dbc04cd700686fbf0d77bd");
    private static readonly MongoId ReadPatchTask = new("68d6894a05ab6c954c01f65e");
    private static readonly MongoId HandInPatchesTask = new("68caba2ae86db94cdc051418");
    private static readonly MongoId TourFirstTask = new("6895bbb0e7dac53c7c08797b");
    private static readonly MongoId FailedTask = new("69fd20990edd2aeacb081867");

    private QuestController _questController = default!;

    [OneTimeSetUp]
    public void Initialize()
    {
        _questController = DI.GetInstance().GetService<QuestController>();
    }

    [Test]
    public async Task CompleteStoryQuest_AfterReadingPatch_DoesNotRepeatTheQuestsThePatchStarted()
    {
        var sessionId = await CreateProfile(ReadPatchTask);

        var startedByPatch = _questController
            .GetCompletableItemQuests(sessionId, new CompletableItemQuestsRequest { CompletableItemId = BogatyrsPatch })
            .Select(quest => quest.Id)
            .ToList();
        var startedByCompletion = _questController
            .CompleteStoryQuest(sessionId, new CompleteStoryQuestRequest { QuestId = ReadPatchTask })
            .Templates.Select(quest => quest.Id)
            .ToList();

        Assert.That(startedByPatch, Does.Contain(HandInPatchesTask));
        Assert.That(startedByCompletion.Intersect(startedByPatch), Is.Empty);
    }

    [Test]
    public async Task FailStoryQuest_AfterACompletion_DoesNotRepeatTheQuestsTheCompletionStarted()
    {
        var sessionId = await CreateProfile(TourFirstTask, FailedTask);

        var startedByCompletion = _questController
            .CompleteStoryQuest(sessionId, new CompleteStoryQuestRequest { QuestId = TourFirstTask })
            .Templates.Select(quest => quest.Id)
            .ToList();
        var openedByFailure = _questController
            .FailStoryQuest(sessionId, new FailStoryQuestRequest { QuestId = FailedTask })
            .Quests.Select(quest => quest.Id)
            .ToList();

        Assert.That(startedByCompletion, Is.Not.Empty);
        Assert.That(openedByFailure.Intersect(startedByCompletion), Is.Empty);
    }

    [Test]
    public async Task FailStoryQuest_EighthTourTask_SendsTheLastTaskAsStarted()
    {
        var eighthTask = new MongoId("69029e0aede95b6cf90c04f7");
        var lastTask = new MongoId("68c6a8551dfbf3fb78018562");
        var sessionId = await CreateProfile(new MongoId("68cbd33676fe74b1e80bfd91"), eighthTask);

        var opened = _questController.FailStoryQuest(sessionId, new FailStoryQuestRequest { QuestId = eighthTask }).Quests;

        Assert.That(opened.Single(quest => quest.Id == lastTask).Status, Is.EqualTo(QuestStatusEnum.Started));
    }

    private static async Task<MongoId> CreateProfile(params MongoId[] startedQuests)
    {
        var sessionId = await DeveloperProfile.Create("Usec");
        var pmc = DI.GetInstance().GetService<SaveServer>().GetProfile(sessionId).CharacterData!.PmcData!;
        pmc.CompletableItems = [];
        pmc.Quests = [];
        foreach (var questId in startedQuests)
        {
            pmc.Quests.Add(
                new QuestStatus
                {
                    QId = questId,
                    StartTime = 0,
                    Status = QuestStatusEnum.Started,
                    StatusTimers = [],
                }
            );
        }

        return sessionId;
    }
}
