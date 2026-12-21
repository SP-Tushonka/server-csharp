using NUnit.Framework;
using SPTarkov.Server.Core.Helpers.Commerce;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace UnitTests.Tests.Helpers;

[TestFixture]
public class RewardHelperTests
{
    [TestCase(true, true)]
    [TestCase(false, null)]
    [TestCase(null, true)]
    public void ApplyRewards_ItemReward_IsFoundInRaidUnlessTheRewardSaysNo(bool? findInRaid, bool? expected)
    {
        var itemId = new MongoId();
        var reward = new Reward
        {
            Id = new MongoId(),
            Type = RewardType.Item,
            Target = itemId,
            Value = 1,
            FindInRaid = findInRaid,
            Items =
            [
                new Item
                {
                    Id = itemId,
                    Template = ItemTpl.BARTER_LEDX_SKIN_TRANSILLUMINATOR,
                    Upd = new Upd { StackObjectsCount = 1 },
                },
            ],
        };
        var pmc = new PmcData { Info = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Info { GameVersion = GameEditions.STANDARD } };
        var profile = new SptProfile
        {
            ProfileInfo = new SPTarkov.Server.Core.Models.Eft.Profile.Info { ProfileId = new MongoId() },
            CharacterData = new Characters { PmcData = pmc },
        };

        var items = DI.GetInstance()
            .GetService<RewardHelper>()
            .ApplyRewards([reward], CustomisationSource.UNLOCKED_IN_GAME, profile, pmc, new MongoId());

        Assert.That(items.Single().Upd!.SpawnedInSession, Is.EqualTo(expected));
    }

    [TestCase("665eeca92f7aedcc900b0437", RewardType.Item, 6, GameEditions.STANDARD, false)]
    [TestCase("665eeca92f7aedcc900b0437", RewardType.Item, 6, GameEditions.EDGE_OF_DARKNESS, true)]
    [TestCase("665eeca92f7aedcc900b0437", RewardType.Item, 6, GameEditions.UNHEARD, true)]
    [TestCase("66631493312343839d032d22", RewardType.Item, 6000, GameEditions.STANDARD, false)]
    [TestCase("66631493312343839d032d22", RewardType.Item, 6000, GameEditions.EDGE_OF_DARKNESS, false)]
    [TestCase("66631493312343839d032d22", RewardType.Item, 6000, GameEditions.UNHEARD, true)]
    [TestCase("666314a50aa5c7436c00908a", RewardType.Pockets, null, GameEditions.STANDARD, true)]
    [TestCase("666314a50aa5c7436c00908a", RewardType.Pockets, null, GameEditions.EDGE_OF_DARKNESS, true)]
    [TestCase("666314a50aa5c7436c00908a", RewardType.Pockets, null, GameEditions.UNHEARD, false)]
    public void RewardIsForGameEdition_EditionReward_OnlyGoesToItsEditions(
        string questId,
        RewardType type,
        double? value,
        string gameVersion,
        bool expected
    )
    {
        var reward = DI.GetInstance()
            .GetService<TemplateTable>()
            .Quests[new MongoId(questId)]
            .Rewards!["Success"]
            .Single(reward => reward.Type == type && reward.Value == value);

        Assert.That(DI.GetInstance().GetService<RewardHelper>().RewardIsForGameEdition(reward, gameVersion), Is.EqualTo(expected));
    }

    [Test]
    public void RewardIsForGameEdition_OtherQuestRewards_GoToEveryEdition()
    {
        string[] editionQuests = ["665eeca92f7aedcc900b0437", "66631493312343839d032d22", "666314a50aa5c7436c00908a"];
        var rewardHelper = DI.GetInstance().GetService<RewardHelper>();

        foreach (var (questId, quest) in DI.GetInstance().GetService<TemplateTable>().Quests)
        {
            if (editionQuests.Contains(questId.ToString()))
            {
                continue;
            }

            foreach (var reward in quest.Rewards!.Values.SelectMany(rewards => rewards))
            {
                Assert.That(rewardHelper.RewardIsForGameEdition(reward, GameEditions.STANDARD), Is.True, $"{questId} {reward.Id}");
            }
        }
    }
}
