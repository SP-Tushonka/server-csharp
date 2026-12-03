using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Cloners;

namespace SPTarkov.Server.Core.Generators.RepeatableQuests;

/// <summary>
///     Hands out repeatable quests drawn from a fixed pool of captured quests, for groups whose quests are not generated
/// </summary>
[Injectable]
public class FixedRepeatableQuestGenerator(TemplateTable templateTable, RandomUtil randomUtil, ICloner cloner)
{
    /// <summary>
    ///     Check whether a profile has unlocked a fixed repeatable group
    /// </summary>
    /// <param name="pmcData">Player profile</param>
    /// <param name="groupConfig">Group to check</param>
    /// <returns>True when the group has quests and its unlocking quest, if any, succeeded</returns>
    public bool IsUnlocked(PmcData pmcData, FixedRepeatableQuestConfig groupConfig)
    {
        if (GetPool(groupConfig.Name).Count == 0)
        {
            return false;
        }

        return groupConfig.UnlockedByQuest is null || pmcData.GetQuestStatus(groupConfig.UnlockedByQuest.Value) == QuestStatusEnum.Success;
    }

    /// <summary>
    ///     Draw quests from a group's pool
    /// </summary>
    /// <param name="groupConfig">Group to draw for</param>
    /// <param name="count">Number of quests wanted</param>
    /// <param name="excludedQuest">Quest being replaced, its template is not drawn again while others remain</param>
    /// <returns>Quests ready to hand to the player</returns>
    public List<RepeatableQuest> Draw(FixedRepeatableQuestConfig groupConfig, int count, RepeatableQuest? excludedQuest = null)
    {
        var pool = GetPool(groupConfig.Name);
        if (count <= 0)
        {
            return [];
        }

        var candidates = excludedQuest is null ? pool : pool.Where(template => !SameTask(template, excludedQuest)).ToList();
        if (candidates.Count == 0)
        {
            candidates = pool;
        }

        return randomUtil
            .DrawRandomFromList(candidates, Math.Min(count, candidates.Count), false)
            .Select(template => CreateQuest(template, groupConfig.Name))
            .ToList();
    }

    protected List<RepeatableQuest> GetPool(string groupName)
    {
        return templateTable.RepeatableQuests.FixedPools?.GetValueOrDefault(groupName) ?? [];
    }

    // Copies get new ids so the same template can come back on a later day without clashing with its finished copy
    protected RepeatableQuest CreateQuest(RepeatableQuest template, string groupName)
    {
        var quest = cloner.Clone(template)!;
        quest.Id = new MongoId();
        quest.SptRepatableGroupName = groupName;

        foreach (
            var condition in quest.Conditions.AvailableForFinish.Concat(quest.Conditions.AvailableForStart).Concat(quest.Conditions.Fail)
        )
        {
            condition.Id = new MongoId();
        }

        foreach (var reward in quest.Rewards?.Values.SelectMany(rewards => rewards) ?? [])
        {
            reward.Id = new MongoId();
            if (reward.Items?.Count > 0)
            {
                var targetIndex = reward.Items.FindIndex(item => item.Id.ToString() == reward.Target);
                reward.Items = reward.Items.ReplaceIDs().ToList();
                reward.Target = reward.Items[Math.Max(targetIndex, 0)].Id.ToString();
            }
        }

        return quest;
    }

    protected static bool SameTask(RepeatableQuest template, RepeatableQuest quest)
    {
        var templateTargets = template.Conditions.AvailableForFinish.SelectMany(condition => condition.Target?.List ?? []).ToHashSet();
        var questTargets = quest.Conditions.AvailableForFinish.SelectMany(condition => condition.Target?.List ?? []);

        return templateTargets.SetEquals(questTargets);
    }
}
