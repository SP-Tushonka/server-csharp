using NUnit.Framework;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Utils.Cloners;

namespace UnitTests.Tests.Services;

[TestFixture]
public class ProfileFixerServiceTests
{
    private static readonly MongoId LabyrinthTask = new("68e3a3d2ff05916c250a898b");
    private static readonly MongoId ScientistTape = new("688897992f6b5b76380e6af9");
    private static readonly MongoId LeshyDiary = new("68d2fd582ca1a737d107b84f");

    private ProfileFixerService _profileFixer = null!;

    [OneTimeSetUp]
    public void Initialize()
    {
        _profileFixer = DI.GetInstance().GetService<ProfileFixerService>();
    }

    [Test]
    public void RemoveDuplicateQuests_QuestRecordedTwice_KeepsTheFirstRecord()
    {
        var daily = new MongoId();
        var first = CreateQuest(daily, QuestStatusEnum.Success);
        var pmc = new PmcData { Quests = [first, CreateQuest(daily, QuestStatusEnum.Started)] };

        _profileFixer.RemoveDuplicateQuests(pmc);

        Assert.That(pmc.Quests, Has.Count.EqualTo(1));
        Assert.That(pmc.Quests[0], Is.SameAs(first));
    }

    [Test]
    public void RemoveDuplicateQuests_OtherQuests_KeepsThemInOrder()
    {
        var daily = new MongoId();
        var before = CreateQuest(new MongoId(), QuestStatusEnum.Started);
        var first = CreateQuest(daily, QuestStatusEnum.Started);
        var after = CreateQuest(new MongoId(), QuestStatusEnum.Success);
        var pmc = new PmcData { Quests = [before, first, after, CreateQuest(daily, QuestStatusEnum.Started)] };

        _profileFixer.RemoveDuplicateQuests(pmc);

        Assert.That(pmc.Quests, Is.EqualTo(new[] { before, first, after }).AsCollection);
    }

    [Test]
    public void RemoveDuplicateQuests_NoQuests_DoesNothing()
    {
        var pmc = new PmcData { Quests = null };

        Assert.DoesNotThrow(() => _profileFixer.RemoveDuplicateQuests(pmc));
        Assert.That(pmc.Quests, Is.Null);
    }

    [Test]
    public void CheckForAndFixPmcProfileIssues_FinishedQuest_MarksOnlyItsRequiredNotesAsRead()
    {
        var pmc = CreateProfile(CreateQuest(LabyrinthTask, QuestStatusEnum.Success));

        _profileFixer.CheckForAndFixPmcProfileIssues(pmc);

        Assert.That(pmc.CompletableItems!.GetValueOrDefault(ScientistTape), Is.True);
        Assert.That(pmc.CompletableItems, Does.Not.ContainKey(LeshyDiary));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void CheckForAndFixPmcProfileIssues_OptionalNoteAlreadyListed_KeepsItsState(bool read)
    {
        var pmc = CreateProfile(CreateQuest(LabyrinthTask, QuestStatusEnum.Success));
        pmc.CompletableItems = new Dictionary<MongoId, bool> { [LeshyDiary] = read };

        _profileFixer.CheckForAndFixPmcProfileIssues(pmc);

        Assert.That(pmc.CompletableItems[LeshyDiary], Is.EqualTo(read));
    }

    private static PmcData CreateProfile(QuestStatus quest)
    {
        var template = DI.GetInstance().GetService<ProfileHelper>().GetProfileTemplateForSide("Standard", "Usec");
        var pmc = DI.GetInstance().GetService<ICloner>().Clone(template)!.Character!;
        pmc.Id = new MongoId();
        pmc.Inventory!.Items = [];
        pmc.Quests = [quest];
        pmc.CompletableItems = [];

        return pmc;
    }

    private static QuestStatus CreateQuest(MongoId questId, QuestStatusEnum status)
    {
        return new QuestStatus
        {
            QId = questId,
            StartTime = 1,
            Status = status,
            StatusTimers = new Dictionary<QuestStatusEnum, double> { { status, 1 } },
            CompletedConditions = [],
        };
    }
}
