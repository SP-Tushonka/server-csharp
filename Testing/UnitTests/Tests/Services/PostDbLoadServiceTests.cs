using NUnit.Framework;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace UnitTests.Tests.Services;

[TestFixture]
public class PostDbLoadServiceTests
{
    [Test]
    public void PerformPostDbLoadActions_UpgradeOnlyCraft_IsOpenToUnheardProfiles()
    {
        var recipes = DI.GetInstance().GetService<HideoutTable>().Production.Recipes;

        var injectorCraft = recipes.Single(recipe => recipe.Id == new MongoId("66509e8c9398c9c9e10a31bb"));

        Assert.That(
            injectorCraft.Requirements.Single(requirement => requirement.Type == "GameVersion").GameVersions,
            Is.SupersetOf(new[] { GameEditions.EDGE_OF_DARKNESS, GameEditions.EDGE_OF_DARKNESS_TO_UNHEARD, GameEditions.UNHEARD })
        );
    }
}
