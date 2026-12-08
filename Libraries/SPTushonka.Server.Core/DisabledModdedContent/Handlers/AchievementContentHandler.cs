using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace SPTarkov.Server.Core.DisabledModdedContent.Handlers;

/// <summary>
///     Keeps completed achievements and achievement progress of disabled mods. Without it the login cleanup deletes the
///     progress counters of any achievement it cannot find
/// </summary>
[Injectable]
public sealed class AchievementContentHandler(TemplateTable templateTable) : AbstractDisabledModdedContentHandler
{
    public const string SectionName = "achievements";

    public override string HandlerName
    {
        get { return SectionName; }
    }

    // Quest counters are stored with their quest, so only what is left over can belong to an achievement
    public override IEnumerable<Type> PrerequisiteHandlers { get; } = [typeof(QuestContentHandler)];

    public override bool CanStore(SptProfile profile, DisabledModdedContentContext context)
    {
        var pmcData = profile.CharacterData!.PmcData!;
        var achievementIds = GetAchievementIds();

        return (pmcData.Achievements?.Keys.Any(id => !achievementIds.Contains(id)) ?? false) || GetUnknownCounters(pmcData).Count > 0;
    }

    public override void Store(SptProfile profile, DisabledModdedContentContext context)
    {
        var pmcData = profile.CharacterData!.PmcData!;
        var achievementIds = GetAchievementIds();
        var section = context.GetSection<DisabledAchievementSection>(HandlerName) ?? new DisabledAchievementSection();

        foreach (
            var (achievementId, completedAt) in pmcData.Achievements?.Where(entry => !achievementIds.Contains(entry.Key)).ToList() ?? []
        )
        {
            section.Completed[achievementId] = completedAt;
            pmcData.Achievements!.Remove(achievementId);
            context.ReportStored(DisabledModdedContentCategory.Achievements, achievementId.ToString());
        }

        foreach (var (counterId, counter) in GetUnknownCounters(pmcData))
        {
            section.Counters[counterId] = counter;
            pmcData.TaskConditionCounters!.Remove(counterId);
        }

        SaveSection(section, context);
    }

    public override void Restore(SptProfile profile, DisabledModdedContentContext context)
    {
        var pmcData = profile.CharacterData!.PmcData!;
        var achievementIds = GetAchievementIds();
        var section = context.GetSection<DisabledAchievementSection>(HandlerName)!;

        foreach (var (achievementId, completedAt) in section.Completed.Where(entry => achievementIds.Contains(entry.Key)).ToList())
        {
            pmcData.Achievements ??= [];
            pmcData.Achievements.TryAdd(achievementId, completedAt);
            section.Completed.Remove(achievementId);
            context.ReportRestored(DisabledModdedContentCategory.Achievements, achievementId.ToString());
        }

        var returnedCounters = section.Counters.Where(counter =>
            counter.Value.SourceId is not null
            && (achievementIds.Contains(counter.Value.SourceId.Value) || templateTable.Quests.ContainsKey(counter.Value.SourceId.Value))
        );
        foreach (var (counterId, counter) in returnedCounters.ToList())
        {
            pmcData.TaskConditionCounters ??= [];
            pmcData.TaskConditionCounters.TryAdd(counterId, counter);
            section.Counters.Remove(counterId);
        }

        SaveSection(section, context);
    }

    private HashSet<MongoId> GetAchievementIds()
    {
        return templateTable.Achievements.Concat(templateTable.CustomAchievements).Select(achievement => achievement.Id).ToHashSet();
    }

    private Dictionary<MongoId, TaskConditionCounter> GetUnknownCounters(PmcData pmcData)
    {
        var achievementIds = GetAchievementIds();
        var knownSourceIds = (pmcData.Quests ?? [])
            .Select(quest => quest.QId)
            .Concat(
                (pmcData.RepeatableQuests ?? []).SelectMany(repeatable =>
                    (repeatable.ActiveQuests ?? []).Concat(repeatable.InactiveQuests ?? []).Select(quest => quest.Id)
                )
            )
            .ToHashSet();

        return pmcData
                .TaskConditionCounters?.Where(counter =>
                    counter.Value.SourceId is not null
                    && !knownSourceIds.Contains(counter.Value.SourceId.Value)
                    && !achievementIds.Contains(counter.Value.SourceId.Value)
                    && !templateTable.Quests.ContainsKey(counter.Value.SourceId.Value)
                )
                .ToDictionary()
            ?? [];
    }

    private void SaveSection(DisabledAchievementSection section, DisabledModdedContentContext context)
    {
        SaveOrRemoveSection(context, section, section.Completed.Count == 0 && section.Counters.Count == 0);
    }
}
