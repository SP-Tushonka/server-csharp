using System.Text.Json.Nodes;
using SPTarkov.DI.Annotations;

namespace SPTarkov.Server.Core.Migration.Migrations._5._0;

/// <summary>
///     Profiles made before 1.0 lack fields the 1.x client gets on every profile. Add them with the values a new profile
///     starts with.
/// </summary>
[Injectable]
public sealed class AddMissingProfileFields : AbstractProfileMigration
{
    private static readonly Dictionary<string, string> Defaults = new()
    {
        ["characters.pmc.BattlePassProgress"] = "[]",
        ["characters.pmc.BattlePassUniversalDocumentBalance"] = "0",
        ["characters.pmc.SeasonalPerks"] = "[]",
        ["characters.pmc.SeasonalPerkEffectParameters"] = "{}",
        ["characters.pmc.SeasonalRewards"] = "[]",
        ["characters.pmc.Ending"] = """{"current":"","achieved":[]}""",
        ["characters.pmc.QuestNotes"] = "{}",
        ["characters.pmc.ReadQuestData"] = "[]",
        ["characters.pmc.CompletableItems"] = "{}",
        ["characters.pmc.UnlockedLocations"] = "[]",
        ["characters.pmc.TarCoinBalance"] = "0",
        ["characters.pmc.Hideout.MannequinPoses"] = "{}",
        ["characters.pmc.Info.PrestigeLevel"] = "0",
        ["characters.scav.Info.PrestigeLevel"] = "0",
        ["characters.scav.Variables"] = "{}",
    };

    public override string MigrationName
    {
        get { return "AddMissingProfileFields500"; }
    }

    public override bool CanMigrate(JsonObject profile, IEnumerable<IProfileMigration> previouslyRanMigrations)
    {
        return Defaults.Keys.Any(path => ParentMissingField(profile, path, out _) is not null);
    }

    public override JsonObject? Migrate(JsonObject profile)
    {
        foreach (var (path, value) in Defaults)
        {
            var parent = ParentMissingField(profile, path, out var field);
            if (parent is not null)
            {
                parent[field] = JsonNode.Parse(value);
            }
        }

        return base.Migrate(profile);
    }

    private static JsonObject? ParentMissingField(JsonObject profile, string path, out string field)
    {
        var parts = path.Split('.');
        field = parts[^1];

        JsonNode? node = profile;
        foreach (var part in parts[..^1])
        {
            node = node?[part];
        }

        return node is JsonObject parent && parent[field] is null ? parent : null;
    }
}
