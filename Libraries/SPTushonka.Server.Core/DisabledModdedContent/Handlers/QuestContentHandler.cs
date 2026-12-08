using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace SPTarkov.Server.Core.DisabledModdedContent.Handlers;

[Injectable]
public sealed class QuestContentHandler(DisabledModdedItemHelper itemHelper, TemplateTable templateTable, TradersTable tradersTable)
    : AbstractDisabledModdedContentHandler
{
    public override string HandlerName
    {
        get { return "quests"; }
    }

    public override bool CanStore(SptProfile profile, DisabledModdedContentContext context)
    {
        var pmcData = profile.CharacterData!.PmcData!;

        return GetMissingQuests(pmcData).Count > 0 || (pmcData.RepeatableQuests?.Any(repeatable => GetBrokenRepeatables(repeatable).Any()) ?? false);
    }

    public override void Store(SptProfile profile, DisabledModdedContentContext context)
    {
        var pmcData = profile.CharacterData!.PmcData!;
        var scavData = profile.CharacterData.ScavData;
        var stored = context.GetSection<List<DisabledQuest>>(HandlerName) ?? [];

        // Repeatable quests rotate on their own, so these are dropped with their progress instead of stored
        foreach (var repeatable in pmcData.RepeatableQuests ?? [])
        {
            foreach (var brokenQuest in GetBrokenRepeatables(repeatable).ToList())
            {
                repeatable.ActiveQuests?.Remove(brokenQuest);
                repeatable.InactiveQuests?.Remove(brokenQuest);
                repeatable.ChangeRequirement.Remove(brokenQuest.Id);

                // Accepted scav quests are copied to the scav profile so they show up in raid
                foreach (var character in new[] { pmcData, scavData })
                {
                    character?.Quests?.RemoveAll(quest => quest.QId == brokenQuest.Id);
                    TakeCounters(character, brokenQuest.Id);
                }

                context.ReportRemoved(DisabledModdedContentCategory.Quests, brokenQuest.Id.ToString());
            }
        }

        foreach (var quest in GetMissingQuests(pmcData))
        {
            stored.Add(new DisabledQuest { Status = quest, Counters = TakeCounters(pmcData, quest.QId) });
            pmcData.Quests!.Remove(quest);
            context.ReportStored(DisabledModdedContentCategory.Quests, quest.QId.ToString());
        }

        SaveSection(stored, context);
    }

    public override void Restore(SptProfile profile, DisabledModdedContentContext context)
    {
        var pmcData = profile.CharacterData!.PmcData!;
        var stored = context.GetSection<List<DisabledQuest>>(HandlerName)!;

        foreach (var quest in stored.Where(quest => templateTable.Quests.ContainsKey(quest.Status.QId)).ToList())
        {
            pmcData.Quests ??= [];
            if (pmcData.Quests.All(existing => existing.QId != quest.Status.QId))
            {
                pmcData.Quests.Add(quest.Status);
            }

            pmcData.TaskConditionCounters ??= [];
            foreach (var (counterId, counter) in quest.Counters)
            {
                pmcData.TaskConditionCounters[counterId] = counter;
            }

            stored.Remove(quest);
            context.ReportRestored(DisabledModdedContentCategory.Quests, quest.Status.QId.ToString());
        }

        SaveSection(stored, context);
    }

    private List<QuestStatus> GetMissingQuests(PmcData pmcData)
    {
        var repeatableIds = pmcData.RepeatableQuests?.SelectMany(GetRepeatableQuestIds).ToHashSet() ?? [];

        return pmcData.Quests?.Where(quest => !templateTable.Quests.ContainsKey(quest.QId) && !repeatableIds.Contains(quest.QId)).ToList()
            ?? [];
    }

    private static IEnumerable<MongoId> GetRepeatableQuestIds(PmcDataRepeatableQuest repeatable)
    {
        return (repeatable.ActiveQuests ?? []).Concat(repeatable.InactiveQuests ?? []).Select(quest => quest.Id);
    }

    private static Dictionary<MongoId, TaskConditionCounter> TakeCounters(PmcData? character, MongoId questId)
    {
        var counters = character?.TaskConditionCounters?.Where(counter => counter.Value.SourceId == questId).ToDictionary() ?? [];
        foreach (var counterId in counters.Keys)
        {
            character!.TaskConditionCounters!.Remove(counterId);
        }

        return counters;
    }

    private IEnumerable<RepeatableQuest> GetBrokenRepeatables(PmcDataRepeatableQuest repeatable)
    {
        return (repeatable.ActiveQuests ?? []).Concat(repeatable.InactiveQuests ?? []).Where(IsBrokenRepeatable);
    }

    private bool IsBrokenRepeatable(RepeatableQuest quest)
    {
        if (!tradersTable.ContainsKey(quest.TraderId))
        {
            return true;
        }

        var hasMissingReward =
            quest.Rewards is not null
            && quest.Rewards.TryGetValue("Success", out var rewards)
            && rewards.Any(reward => reward.Type == RewardType.Item && itemHelper.HasMissingItem(reward.Items));

        return hasMissingReward || (quest.Conditions.AvailableForFinish?.Any(RequiresMissingItem) ?? false);
    }

    private bool RequiresMissingItem(QuestCondition condition)
    {
        var targets = condition.ConditionType is "HandoverItem" or "FindItem" ? condition.Target?.List ?? [] : [];
        var counterItems = condition.Counter?.Conditions?.SelectMany(GetRequiredItems) ?? [];

        return targets.Concat(counterItems).Any(id => MongoId.IsValidMongoId(id) && itemHelper.IsItemMissing(id));
    }

    // Exclusive lists only name what the player must not use, so a missing item there never blocks the quest
    private static IEnumerable<string> GetRequiredItems(QuestConditionCounterCondition condition)
    {
        return (condition.Weapon ?? [])
            .Concat(condition.EquipmentInclusive?.SelectMany(group => group) ?? [])
            .Concat(condition.WeaponModsInclusive?.SelectMany(group => group) ?? [])
            .Concat(condition.EnemyEquipmentInclusive?.SelectMany(group => group) ?? []);
    }

    private void SaveSection(List<DisabledQuest> stored, DisabledModdedContentContext context)
    {
        SaveOrRemoveSection(context, stored, stored.Count == 0);
    }
}
