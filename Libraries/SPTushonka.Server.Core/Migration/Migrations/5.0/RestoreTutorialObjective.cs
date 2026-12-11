using System.Text.Json.Nodes;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace SPTarkov.Server.Core.Migration.Migrations._5._0;

/// <summary>
///     Finishing the tutorial completed its quest without recording the quest's objective, and the client shows such
///     an objective as failed. A completed tutorial quest gets its objectives recorded.
/// </summary>
[Injectable]
public sealed class RestoreTutorialObjective(GlobalTable globalTable, TemplateTable templateTable) : AbstractProfileMigration
{
    public override string MigrationName
    {
        get { return "RestoreTutorialObjective500"; }
    }

    public override bool CanMigrate(JsonObject profile, IEnumerable<IProfileMigration> previouslyRanMigrations)
    {
        return MissingObjectives(profile, out _).Count > 0;
    }

    public override JsonObject? Migrate(JsonObject profile)
    {
        var missing = MissingObjectives(profile, out var quest);
        if (quest is not null && missing.Count > 0)
        {
            if (quest["completedConditions"] is not JsonArray completed)
            {
                quest["completedConditions"] = completed = [];
            }

            foreach (var conditionId in missing)
            {
                completed.Add(conditionId);
            }
        }

        return base.Migrate(profile);
    }

    private List<string> MissingObjectives(JsonObject profile, out JsonObject? profileQuest)
    {
        profileQuest = null;
        var questId = globalTable.Configuration.Tutorial.TutorAutoStartQuestId;
        if (
            !profile.TryGetArray(out var quests, "characters", "pmc", "Quests")
            || !templateTable.Quests.TryGetValue(new MongoId(questId), out var quest)
        )
        {
            return [];
        }

        profileQuest = quests.FirstOrDefault(entry => entry.TryGetValue<string>(out var id, "qid") && id == questId) as JsonObject;
        if (profileQuest is null || !profileQuest.TryGetValue<int>(out var status, "status") || status != (int)QuestStatusEnum.Success)
        {
            return [];
        }

        var completed = (profileQuest["completedConditions"] as JsonArray)?.Select(condition => condition?.GetValue<string>()).ToHashSet();

        return quest
            .Conditions.AvailableForFinish.Select(condition => condition.Id.ToString())
            .Where(conditionId => completed is null || !completed.Contains(conditionId))
            .ToList();
    }
}
