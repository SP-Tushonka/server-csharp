using System.Text.Json.Nodes;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Utils;

namespace SPTarkov.Server.Core.Migration.Migrations._5._0;

/// <summary>
///     Adds the profile only quests a profile is missing while their partner quest already runs or succeeded. Without
///     the Unheard one the documents in A.P.'s hidden room never spawn
/// </summary>
[Injectable]
public sealed class AddProfileOnlyQuests(QuestConfig questConfig, JsonUtil jsonUtil, TimeUtil timeUtil) : AbstractProfileMigration
{
    public override string MigrationName
    {
        get { return "AddProfileOnlyQuests500"; }
    }

    public override bool CanMigrate(JsonObject profile, IEnumerable<IProfileMigration> previouslyRanMigrations)
    {
        return MissingRecords(profile).Count > 0;
    }

    public override JsonObject? Migrate(JsonObject profile)
    {
        var missing = MissingRecords(profile);
        if (missing.Count > 0 && profile.TryGetObject(out var pmc, "characters", "pmc") && pmc.TryGetArray(out var quests, "Quests"))
        {
            foreach (var record in missing)
            {
                quests.Add(JsonNode.Parse(jsonUtil.Serialize(record)!));
            }
        }

        return base.Migrate(profile);
    }

    private List<QuestStatus> MissingRecords(JsonObject profile)
    {
        if (!profile.TryGetObject(out var pmc, "characters", "pmc") || !pmc.TryGetArray(out var questsJson, "Quests"))
        {
            return [];
        }

        var quests = jsonUtil.Deserialize<List<QuestStatus>>(questsJson.ToJsonString()) ?? [];
        var now = timeUtil.GetTimeStamp();

        return questConfig
            .ProfileOnlyQuests.Where(pair => quests.All(quest => quest.QId != pair.Key))
            .Select(pair =>
                StoryProgressHelper.ProfileOnlyQuestRecord(pair.Key, quests.FirstOrDefault(quest => quest.QId == pair.Value), now)
            )
            .OfType<QuestStatus>()
            .ToList();
    }
}
