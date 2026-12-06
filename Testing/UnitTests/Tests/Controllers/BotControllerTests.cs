using NUnit.Framework;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Bot;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Servers;

namespace UnitTests.Tests.Controllers;

[TestFixture]
public class BotControllerTests
{
    [TestCase("bossScourgeEventLab")]
    [TestCase("followerScourgeEventLab")]
    [TestCase("crazyAssaultEvent")]
    public async Task Generate_EventRoleWithItsOwnBotType_GeneratesThatRole(string role)
    {
        var sessionId = new MongoId();
        DI.GetInstance().GetService<SaveServer>().CreateProfile(new Info { ProfileId = sessionId });

        var bots = (
            await DI.GetInstance()
                .GetService<BotController>()
                .Generate(
                    sessionId,
                    new GenerateBotsRequestData
                    {
                        Conditions = [new GenerateCondition { Role = role, Limit = 1, Difficulty = "normal" }],
                    }
                )
        ).ToList();

        Assert.That(bots, Is.Not.Empty);
        Assert.That(bots.Select(bot => bot!.Info!.Settings!.Role), Has.All.EqualTo(role));
    }
}
