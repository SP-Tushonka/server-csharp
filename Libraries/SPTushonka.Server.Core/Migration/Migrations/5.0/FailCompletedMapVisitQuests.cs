using System.Text.Json.Nodes;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace SPTarkov.Server.Core.Migration.Migrations._5._0;

/// <summary>
///     The map visit objectives of the Tour chapter only complete once a hidden quest fails. Fail the hidden quests that
///     were completed instead, or the objective can never be finished.
/// </summary>
[Injectable]
public sealed class FailCompletedMapVisitQuests(TemplateTable templateTable) : AbstractProfileMigration
{
    public override string MigrationName
    {
        get { return "FailCompletedMapVisitQuests500"; }
    }

    public override bool CanMigrate(JsonObject profile, IEnumerable<IProfileMigration> previouslyRanMigrations)
    {
        return CompletedQuestsThatShouldFail(profile).Count > 0;
    }

    public override JsonObject? Migrate(JsonObject profile)
    {
        foreach (var quest in CompletedQuestsThatShouldFail(profile))
        {
            quest["status"] = (int)QuestStatusEnum.Fail;
            quest["completedConditions"] = new JsonArray();

            if (quest["statusTimers"] is JsonObject timers)
            {
                var completedAt = timers[TimerKey(QuestStatusEnum.Success)]?.DeepClone();
                timers.Remove(TimerKey(QuestStatusEnum.AvailableForFinish));
                timers.Remove(TimerKey(QuestStatusEnum.Success));
                timers[TimerKey(QuestStatusEnum.Fail)] = completedAt ?? 0;
            }
        }

        return base.Migrate(profile);
    }

    private static string TimerKey(QuestStatusEnum status)
    {
        return ((int)status).ToString();
    }

    private List<JsonObject> CompletedQuestsThatShouldFail(JsonObject profile)
    {
        List<JsonObject> found = [];
        if (!profile.TryGetArray(out var quests, "characters", "pmc", "Quests"))
        {
            return found;
        }

        HashSet<string> mustFail = [];
        foreach (var quest in quests)
        {
            if (HasStatus(quest, QuestStatusEnum.Started) && quest.TryGetValue<string>(out var questId, "qid"))
            {
                AddQuestsThatMustFail(questId, mustFail);
            }
        }

        foreach (var quest in quests)
        {
            if (
                quest is JsonObject completed
                && HasStatus(quest, QuestStatusEnum.Success)
                && quest.TryGetValue<string>(out var questId, "qid")
                && mustFail.Contains(questId)
            )
            {
                found.Add(completed);
            }
        }

        return found;
    }

    private void AddQuestsThatMustFail(string questId, HashSet<string> mustFail)
    {
        foreach (var condition in templateTable.Quests.GetValueOrDefault(new MongoId(questId))?.Conditions.AvailableForFinish ?? [])
        {
            if (
                condition.ConditionType == "Quest"
                && condition.Target?.Item is not null
                && condition.Status?.Contains(QuestStatusEnum.Fail) == true
                && !condition.Status.Contains(QuestStatusEnum.Success)
            )
            {
                mustFail.Add(condition.Target.Item);
            }
        }
    }

    private static bool HasStatus(JsonNode? quest, QuestStatusEnum expected)
    {
        return quest.TryGetValue<int>(out var status, "status") && status == (int)expected;
    }
}
