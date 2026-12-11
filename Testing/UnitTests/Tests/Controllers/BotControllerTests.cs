using System.Text.Json;
using System.Text.Json.Nodes;
using NUnit.Framework;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Bot;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils;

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

    [Test]
    public void GetAllBotDifficulties_OnlyWritesSettingsTheBotTypeHolds()
    {
        var served = DI.GetInstance().GetService<BotController>().GetAllBotDifficulties();
        var extra = new List<string>();
        foreach (var (role, difficulties) in served)
        {
            var path = Path.Combine("SPT_Data", "database", "bots", "types", $"{role}.json");
            if (!File.Exists(path))
            {
                continue;
            }

            var stored = JsonNode.Parse(File.ReadAllText(path))!["difficulty"]!;
            foreach (var (difficulty, settings) in difficulties)
            {
                var written = JsonNode.Parse(JsonSerializer.Serialize(settings, JsonUtil.JsonSerializerOptionsNoIndent))!.AsObject();
                foreach (var (category, values) in written)
                {
                    extra.AddRange(
                        values!.AsObject()
                            .Where(entry => stored[difficulty]?[category]?[entry.Key] is null)
                            .Select(entry => $"{role} {difficulty} {category}.{entry.Key}")
                    );
                }
            }
        }

        // The client fills every setting the server leaves out with its own default, a written model default replaces it
        Assert.That(extra, Is.Empty);
    }
}
