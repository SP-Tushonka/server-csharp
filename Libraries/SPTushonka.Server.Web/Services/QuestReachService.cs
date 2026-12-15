using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace SPTarkov.Server.Web.Services;

/// <summary>
///     Tells which quests a player has played or can still unlock
/// </summary>
[Injectable(InjectionType.Singleton)]
public class QuestReachService(TemplateTable templateTable, QuestAvailabilityHelper questAvailabilityHelper, QuestConfig questConfig)
{
    /// <summary>
    ///     Get the quests a player has played or can still unlock. Quests of an event that is off are left out, as in the game
    /// </summary>
    /// <param name="pmc">PMC to check</param>
    /// <returns>Ids of those quests</returns>
    public HashSet<MongoId> GetReachableQuests(PmcData pmc)
    {
        Dictionary<MongoId, bool> results = [];
        foreach (var quest in pmc.Quests ?? [])
        {
            if (quest.Status is not (QuestStatusEnum.Locked or QuestStatusEnum.AvailableForStart))
            {
                results[quest.QId] = true;
            }
        }

        HashSet<MongoId> reachable = [];
        foreach (var questId in templateTable.Quests.Keys)
        {
            if (questAvailabilityHelper.ShowEventQuestToPlayer(questId) && CanReach(questId, pmc, results))
            {
                reachable.Add(questId);
            }
        }

        return reachable;
    }

    private bool CanReach(MongoId questId, PmcData pmc, Dictionary<MongoId, bool> results)
    {
        if (results.TryGetValue(questId, out var known))
        {
            return known;
        }

        // Quests that need each other would never finish otherwise
        results[questId] = false;

        return results[questId] = IsOffered(questId, pmc) && CanReachNeeds(questId, pmc, results);
    }

    private bool IsOffered(MongoId questId, PmcData pmc)
    {
        return templateTable.Quests.ContainsKey(questId)
            && !questConfig.WithheldQuests.Contains(questId)
            && questAvailabilityHelper.ShowEventQuestToPlayer(questId)
            && !questAvailabilityHelper.QuestIsForOtherSide(pmc.Info?.Side, questId)
            && !questAvailabilityHelper.QuestIsProfileBlacklisted(pmc.Info?.GameVersion, questId)
            && questAvailabilityHelper.QuestIsProfileWhitelisted(pmc.Info?.GameVersion, questId);
    }

    private bool CanReachNeeds(MongoId questId, PmcData pmc, Dictionary<MongoId, bool> results)
    {
        var quest = templateTable.Quests[questId];

        // Story tasks start by rules of their own
        if (quest.IsStoryQuest == true)
        {
            return true;
        }

        foreach (var condition in quest.Conditions.AvailableForStart ?? [])
        {
            if (condition.ConditionType != "Quest")
            {
                continue;
            }

            var targets = condition.Target?.List ?? (condition.Target?.Item is string target ? [target] : []);
            if (targets.Count > 0 && !CanReachAny(targets, pmc, results))
            {
                return false;
            }
        }

        if (questConfig.HiddenVariableGates.TryGetValue(questId, out var gate))
        {
            foreach (var need in gate.Quests ?? [])
            {
                if (!CanReach(need, pmc, results))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private bool CanReachAny(List<string> questIds, PmcData pmc, Dictionary<MongoId, bool> results)
    {
        foreach (var questId in questIds)
        {
            if (CanReach(new MongoId(questId), pmc, results))
            {
                return true;
            }
        }

        return false;
    }
}
