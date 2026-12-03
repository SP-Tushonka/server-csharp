using NUnit.Framework;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Servers;

namespace UnitTests.Tests.Controllers;

[TestFixture]
public class FixedRepeatableQuestTests
{
    private static readonly MongoId PayTheFare = new("6a8b8266f47489e5720a63b7");
    private static readonly MongoId SudakKit = new("6a8c4c7999baf8bd5802f7fe");

    private RepeatableQuestController _controller = default!;
    private SaveServer _saveServer = default!;

    [SetUp]
    public void Setup()
    {
        _controller = DI.GetInstance().GetService<RepeatableQuestController>();
        _saveServer = DI.GetInstance().GetService<SaveServer>();
    }

    [TestCase(QuestStatusEnum.Success, true)]
    [TestCase(QuestStatusEnum.Started, false)]
    public void GetClientRepeatableQuests_PayTheFare_UnlocksRagmansSudakDaily(QuestStatusEnum fareStatus, bool expected)
    {
        var sessionId = AddProfile(fareStatus);

        var group = _controller.GetClientRepeatableQuests(sessionId).FirstOrDefault(repeatable => repeatable.Name == "Daily_icebreaker");

        Assert.That(group is not null, Is.EqualTo(expected));
        if (group is null)
        {
            return;
        }

        var quest = group.ActiveQuests!.Single();
        Assert.That(quest.TraderId, Is.EqualTo(Traders.RAGMAN));
        Assert.That(
            quest.Rewards!["Success"].SelectMany(reward => reward.Items ?? []).Select(item => item.Template),
            Has.All.EqualTo(SudakKit)
        );
        Assert.That(group.ChangeRequirement.Keys, Is.EquivalentTo(new[] { quest.Id }));
    }

    [Test]
    public void GetClientRepeatableQuests_SameDay_KeepsTheDrawnQuest()
    {
        var sessionId = AddProfile(QuestStatusEnum.Success);

        var first = _controller.GetClientRepeatableQuests(sessionId).Single(repeatable => repeatable.Name == "Daily_icebreaker");
        var firstId = first.ActiveQuests!.Single().Id;
        var second = _controller.GetClientRepeatableQuests(sessionId).Single(repeatable => repeatable.Name == "Daily_icebreaker");

        Assert.That(second.ActiveQuests!.Single().Id, Is.EqualTo(firstId));
    }

    private MongoId AddProfile(QuestStatusEnum fareStatus)
    {
        var sessionId = new MongoId();
        var pmc = new PmcData
        {
            Info = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Info
            {
                Side = "Usec",
                Level = 1,
                GameVersion = GameEditions.STANDARD,
            },
            Quests =
            [
                new QuestStatus
                {
                    QId = PayTheFare,
                    StartTime = 0,
                    Status = fareStatus,
                    StatusTimers = new Dictionary<QuestStatusEnum, double> { { fareStatus, 0 } },
                },
            ],
            RepeatableQuests = [],
            TradersInfo = [],
        };

        _saveServer.AddProfile(
            new SptProfile
            {
                ProfileInfo = new SPTarkov.Server.Core.Models.Eft.Profile.Info { ProfileId = sessionId },
                CharacterData = new Characters { PmcData = pmc },
            }
        );

        return sessionId;
    }
}
