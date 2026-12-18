using NUnit.Framework;
using SPTarkov.Server.Core.Helpers.Commerce;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;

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
}
