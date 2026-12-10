using NUnit.Framework;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;

namespace UnitTests.Tests.Helpers;

[TestFixture]
public class QuestTierGateTests
{
    private static readonly MongoId TherapistProgressGroup = new("6a4e4b28629dc64c4001967c");

    private QuestHelper _questHelper = default!;
    private TemplateTable _templateTable = default!;
    private TradersTable _tradersTable = default!;
    private SaveServer _saveServer = default!;

    [SetUp]
    public void Setup()
    {
        _questHelper = DI.GetInstance().GetService<QuestHelper>();
        _templateTable = DI.GetInstance().GetService<TemplateTable>();
        _tradersTable = DI.GetInstance().GetService<TradersTable>();
        _saveServer = DI.GetInstance().GetService<SaveServer>();
    }

    [TestCase(1, false)]
    [TestCase(2, false)]
    [TestCase(3, true)]
    public void GetClientQuests_TierThreeQuestWithItsProgressGroupOpen_IsListedFromLoyaltyThree(int loyaltyLevel, bool listed)
    {
        var group = _templateTable.VariableGroups.First(group => group.Id == TherapistProgressGroup);
        var gated = _templateTable
            .Quests.Values.Where(quest =>
                quest.TraderId == Traders.THERAPIST
                && quest.TierAccessory == 3
                && (quest.Conditions?.AvailableForStart ?? []).Any(condition =>
                    condition.ConditionType == "GlobalVariableValue"
                    && condition.Target?.Item == TherapistProgressGroup.ToString()
                    && condition.Value == 1
                )
            )
            .Select(quest => quest.Id)
            .ToList();
        var sessionId = new MongoId();
        _saveServer.AddProfile(
            new SptProfile
            {
                ProfileInfo = new SPTarkov.Server.Core.Models.Eft.Profile.Info { ProfileId = sessionId, Edition = "Standard" },
                CharacterData = new Characters
                {
                    PmcData = new PmcData
                    {
                        Info = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Info
                        {
                            Side = "Usec",
                            Level = 30,
                            GameVersion = "standard",
                        },
                        Quests = [],
                        // A profile saved with an older flag map holds a tier 3 flag from a quest of a lower tier
                        Variables = new Dictionary<MongoId, int> { { group.Variables.First(), 1 } },
                        TradersInfo = _tradersTable.Keys.ToDictionary(
                            traderId => traderId,
                            traderId => new TraderInfo { LoyaltyLevel = traderId == Traders.THERAPIST ? loyaltyLevel : 1, Unlocked = true }
                        ),
                    },
                },
                SptData = new Spt(),
            }
        );

        var quests = _questHelper.GetClientQuests(sessionId).Select(quest => quest.Id).ToHashSet();

        Assert.That(gated, Is.Not.Empty);
        Assert.That(gated.Count(quests.Contains), Is.EqualTo(listed ? gated.Count : 0));
    }
}
