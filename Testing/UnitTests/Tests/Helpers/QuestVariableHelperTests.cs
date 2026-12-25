using NUnit.Framework;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace UnitTests.Tests.Helpers;

[TestFixture]
public class QuestVariableHelperTests
{
    // Ragman's first group, fully mapped from a live account
    private static readonly MongoId RagmanGroup = new("6a4b339f18db62e03b4f7ded");
    private static readonly MongoId Pathfinder = new("5ae449c386f7744bde357697");
    private static readonly MongoId PathfinderMember = new("6a4b32a22253e683e17702d8");
    private static readonly MongoId TherapistThirdTierGroup = new("6a4e4b28629dc64c4001967c");

    private QuestVariableHelper _helper = default!;
    private TemplateTable _templates = default!;

    [SetUp]
    public void Setup()
    {
        _helper = DI.GetInstance().GetService<QuestVariableHelper>();
        _templates = DI.GetInstance().GetService<TemplateTable>();
    }

    [Test]
    public void RecordCompletion_ExactPair_SetsThatMemberAndReportsIt()
    {
        var pmc = ProfileWithCompleted(Pathfinder);
        var changes = new ProfileChange();

        _helper.RecordCompletion(pmc, Pathfinder, changes);

        Assert.That(pmc.Variables![PathfinderMember], Is.EqualTo(1));
        Assert.That(changes.VariableValues![PathfinderMember], Is.EqualTo(1));
    }

    [Test]
    public void RecordCompletion_Filler_TakesOneFreeMemberOnly()
    {
        // A class with fewer quests than flags sets them all at once, so take one with a quest per flag
        var group = _templates.QuestVariables.Values.First(entry => entry.Fillers.Any(fillers => fillers.Quests.Count >= fillers.Members));
        var members = _templates.VariableGroups.First(entry => entry.Id == group.Id).Variables;
        var filler = group.Fillers.First(fillers => fillers.Quests.Count >= fillers.Members).Quests[0];
        var pmc = ProfileWithCompleted(filler);

        _helper.RecordCompletion(pmc, filler, null);

        var set = members.Where(member => pmc.Variables!.GetValueOrDefault(member) != 0).ToList();
        Assert.That(set, Has.Count.EqualTo(1));
        Assert.That(group.Quests.Values, Does.Not.Contain(set[0]), "a filler must not take a member an exact pair owns");
    }

    [Test]
    public void RecordCompletion_QuestBelowTheGroupsTier_SetsNoMember()
    {
        var healthCarePrivacy = new MongoId("5a68661a86f774500f48afb0");
        var colleagues = new MongoId("5edab736cc183c769d778bc2");
        var members = _templates.VariableGroups.First(entry => entry.Id == TherapistThirdTierGroup).Variables;
        var pmc = ProfileWithCompleted(healthCarePrivacy);

        _helper.RecordCompletion(pmc, healthCarePrivacy, null);

        Assert.That(members.Sum(member => pmc.Variables!.GetValueOrDefault(member)), Is.EqualTo(0));

        pmc = ProfileWithCompleted(healthCarePrivacy, colleagues);
        _helper.RecordCompletion(pmc, colleagues, null);

        Assert.That(members.Sum(member => pmc.Variables!.GetValueOrDefault(member)), Is.EqualTo(1));
    }

    [Test]
    public void QuestVariables_TraderGroupMembers_BelongToQuestsOfTheGroupsTier()
    {
        var misplaced = new List<string>();
        foreach (var (groupId, group) in _templates.QuestVariables)
        {
            var gated = _templates
                .Quests.Values.Where(quest =>
                    (quest.Conditions?.AvailableForStart ?? []).Any(condition =>
                        condition.ConditionType == "GlobalVariableValue" && condition.Target?.Item == groupId.ToString()
                    )
                )
                .ToList();
            var tiers = gated
                .Where(quest => quest.TierAccessory > 0)
                .GroupBy(quest => quest.TierAccessory)
                .OrderByDescending(tier => tier.Count());
            if (gated.Select(quest => quest.TraderId).Distinct().Count() != 1 || !tiers.Any())
            {
                continue;
            }

            var trader = gated[0].TraderId;
            var tier = tiers.First().Key;
            misplaced.AddRange(
                group
                    .Quests.Keys.Select(questId => _templates.Quests[questId])
                    .Where(quest => quest.TraderId != trader || quest.TierAccessory != tier)
                    .Select(quest => $"{quest.Id} tier {quest.TierAccessory} in group {groupId}")
            );
        }

        Assert.That(misplaced, Is.Empty);
    }

    [Test]
    public void SyncAll_RunTwice_ChangesNothingTheSecondTime()
    {
        var pmc = ProfileWithCompleted(Pathfinder, new MongoId("5ae448f286f77448d73c0131"));

        _helper.SyncAll(pmc);
        var first = new Dictionary<MongoId, int>(pmc.Variables!);
        _helper.SyncAll(pmc);

        Assert.That(pmc.Variables, Is.EqualTo(first));
        Assert.That(
            _templates.VariableGroups.First(entry => entry.Id == RagmanGroup).Variables.Sum(member => first.GetValueOrDefault(member)),
            Is.EqualTo(2)
        );
    }

    [Test]
    public void SyncAll_EveryTraderUnlocked_ReachesTheSumTheTicketAsksFor()
    {
        var traderAccess = new MongoId("69169566ac9cac5b598a8a57");
        var everyTrader = new MongoId("67c87a7228d3adac2e09a16f");
        var group = _templates.QuestVariables[traderAccess];
        var members = _templates.VariableGroups.First(entry => entry.Id == traderAccess).Variables;
        var pmc = ProfileWithCompleted([.. group.Quests.Keys, .. group.Fillers.SelectMany(fillers => fillers.Quests)]);
        var asked = _templates.Quests[everyTrader].Conditions!.AvailableForFinish!.Single(c => c.Target?.Item == traderAccess.ToString());

        _helper.SyncAll(pmc);

        Assert.That(members.Sum(member => pmc.Variables!.GetValueOrDefault(member)), Is.EqualTo(asked.Value));
    }

    [TestCase("6916913beb80878779ec9b2b")]
    [TestCase("69168e94736c369c5f8e723d")]
    [TestCase("69169b434ad46aceaff758b6")]
    public void SyncAll_QuestsWithoutAStoryFlagDone_LeavesTheStoryGroupEmpty(string groupId)
    {
        var unheardStep = new MongoId("69009349b7d28358f80b942c");
        var hiddenUnheardStep = new MongoId("69095e244b1c72e4860a37ac");
        var members = _templates.VariableGroups.First(entry => entry.Id == groupId).Variables;
        var pmc = ProfileWithCompleted(
            QuestTpl.TEXTILE_PART_2_BEAR,
            QuestTpl.DRIP_OUT_PART_1_BEAR,
            QuestTpl.DRIP_OUT_PART_2_BEAR,
            QuestTpl.MAKE_AMENDS,
            unheardStep,
            hiddenUnheardStep
        );

        _helper.SyncAll(pmc);

        Assert.That(members.Sum(member => pmc.Variables!.GetValueOrDefault(member)), Is.Zero);
    }

    [Test]
    public void SyncAll_AkimboOrSisyphusDone_SetsTheSameFlag([Values] bool akimbo)
    {
        var pmc = ProfileWithCompleted(akimbo ? QuestTpl.AKIMBO : QuestTpl.SISYPHUS);

        _helper.SyncAll(pmc);

        Assert.That(pmc.Variables!.GetValueOrDefault(new MongoId("6a4b9c63831c7de2744ce6f5")), Is.EqualTo(1));
    }

    private static PmcData ProfileWithCompleted(params MongoId[] quests)
    {
        return new PmcData
        {
            Quests = quests
                .Select(quest => new QuestStatus
                {
                    QId = quest,
                    Status = QuestStatusEnum.Success,
                    StartTime = 0,
                    StatusTimers = [],
                })
                .ToList(),
            Variables = [],
        };
    }
}
