using System.Text.Json.Nodes;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Enums;

namespace SPTarkov.Server.Core.Migration.Migrations._5._0;

/// <summary>
///     Earlier 5.0 builds left the tutorial flag unset until the tutorial was completed. A missing flag marks a profile
///     from before 1.0, which would hide the story from these profiles.
/// </summary>
[Injectable]
public sealed class AddMissingTutorialFlag : AbstractProfileMigration
{
    public override string MigrationName
    {
        get { return "AddMissingTutorialFlag500"; }
    }

    public override bool CanMigrate(JsonObject profile, IEnumerable<IProfileMigration> previouslyRanMigrations)
    {
        // Profiles made by 5.0 get the storyline trader at creation and older ones never do. The version can't tell them
        // apart because migrating a 3.11 profile stamps it with the running server's version
        return profile["spt"]?["tutorialCompleted"] is null
            && profile["characters"]?["pmc"]?["TradersInfo"]?[Traders.STORYLINE.ToString()] is not null;
    }

    public override JsonObject? Migrate(JsonObject profile)
    {
        if (profile["spt"] is JsonObject spt)
        {
            spt["tutorialCompleted"] = false;
        }

        return base.Migrate(profile);
    }
}
