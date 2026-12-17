using NUnit.Framework;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Services.Profile;

namespace UnitTests.Tests.Services;

[TestFixture]
public class ProfileFixerServiceTests
{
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
