using NUnit.Framework;
using SPTarkov.Server.Core.Helpers.Commerce;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace UnitTests.Tests.Helpers;

[TestFixture]
public class QuestRewardHelperTests
{
    [Test]
    public void ApplyMoneyBoost_RewardWithSeveralStacks_BoostsTheWholeAmount()
    {
        var quest = DI.GetInstance().GetService<TemplateTable>().Quests[new MongoId("683421515619c8e2a9031511")];

        var boosted = DI.GetInstance().GetService<QuestRewardHelper>().ApplyMoneyBoost(quest, 10, QuestStatusEnum.Success);

        var reward = boosted.Rewards["Success"].Single(reward => reward.Items?[0].Template == Money.ROUBLES);
        var pmc = new PmcData { Info = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Info { GameVersion = GameEditions.STANDARD } };
        var profile = new SptProfile
        {
            ProfileInfo = new SPTarkov.Server.Core.Models.Eft.Profile.Info { ProfileId = new MongoId() },
            CharacterData = new Characters { PmcData = pmc },
        };
        var items = DI.GetInstance()
            .GetService<RewardHelper>()
            .ApplyRewards([reward], CustomisationSource.UNLOCKED_IN_GAME, profile, pmc, quest.Id);

        Assert.Multiple(() =>
        {
            Assert.That(reward.Value, Is.EqualTo(2750000));
            Assert.That(items.Select(item => item.Upd!.StackObjectsCount), Is.EqualTo(new double?[] { 1000000, 1000000, 750000 }));
        });
    }
}
