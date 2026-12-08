using NUnit.Framework;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Helpers.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Servers;

namespace UnitTests.Tests.Helpers;

[TestFixture]
public class TraderHelperTests
{
    [TestCase(false, true)]
    [TestCase(null, false)]
    public void GetTrader_WipeOnlyTraderMissing_AddedOnlyWithTutorialFlag(bool? tutorialCompleted, bool expected)
    {
        var sessionId = new MongoId();
        var sptData = DI.GetInstance().GetService<ProfileHelper>().GetDefaultSptDataObject();
        sptData.TutorialCompleted = tutorialCompleted;
        var pmc = new PmcData
        {
            Info = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Info { Side = "Usec", Level = 1 },
            TradersInfo = [],
        };
        DI.GetInstance()
            .GetService<SaveServer>()
            .AddProfile(
                new SptProfile
                {
                    ProfileInfo = new SPTarkov.Server.Core.Models.Eft.Profile.Info { ProfileId = sessionId, Edition = "Standard" },
                    CharacterData = new Characters { PmcData = pmc, ScavData = new PmcData() },
                    SptData = sptData,
                }
            );

        DI.GetInstance().GetService<TraderHelper>().GetTrader(Traders.STORYLINE, sessionId);

        Assert.That(pmc.TradersInfo.ContainsKey(Traders.STORYLINE), Is.EqualTo(expected));
    }
}
