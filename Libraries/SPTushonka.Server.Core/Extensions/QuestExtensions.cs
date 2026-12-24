using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace SPTarkov.Server.Core.Extensions;

public static class QuestExtensions
{
    /// <summary>
    ///     Check whether the player has read every note, tape or patch a quest's start conditions ask for
    /// </summary>
    /// <param name="quest">Quest to check</param>
    /// <param name="profile">Player profile</param>
    /// <returns>True when every CompletableItem start condition holds</returns>
    public static bool CompletableItemRequirementsMet(this Quest quest, PmcData profile)
    {
        return (quest.Conditions?.AvailableForStart ?? [])
            .Where(condition => condition.ConditionType == "CompletableItem" && condition.Target?.Item is not null)
            .All(condition => profile.CompletableItems?.GetValueOrDefault(condition.Target!.Item!) ?? false);
    }

    /// <summary>
    ///     Check whether the player has read an item that starts a quest by itself
    /// </summary>
    /// <param name="quest">Quest to check</param>
    /// <param name="profile">Player profile</param>
    /// <returns>True when any of the quest's CompletableItem auto start conditions holds</returns>
    public static bool AutoStartConditionsMet(this Quest quest, PmcData profile)
    {
        foreach (var condition in quest.Conditions?.AutoStart ?? [])
        {
            if (
                condition.ConditionType == "CompletableItem"
                && condition.Target?.Item is not null
                && profile.CompletableItems?.GetValueOrDefault(condition.Target.Item) == true
            )
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Get the notes, tapes and patches the player has to read to finish a quest
    /// </summary>
    /// <param name="quest">Quest to read the objectives of</param>
    /// <returns>Item templates, without those of optional objectives</returns>
    public static List<MongoId> GetRequiredCompletableItems(this Quest quest)
    {
        List<MongoId> required = [];
        foreach (var condition in quest.Conditions?.AvailableForFinish ?? [])
        {
            if (condition.ConditionType == "CompletableItem" && condition.Target?.Item is not null && !condition.IsOptional())
            {
                required.Add(condition.Target.Item);
            }
        }

        return required;
    }

    /// <summary>
    ///     Check the prestige level a quest asks for, such as the New Beginning quest each prestige level requires
    /// </summary>
    /// <param name="quest">Quest to check</param>
    /// <param name="profile">Player profile</param>
    /// <returns>True when every PrestigeLevel start condition holds</returns>
    public static bool PrestigeLevelRequirementsMet(this Quest quest, PmcData profile)
    {
        // Every prestige on this server is PvE
        var prestigeLevel = profile.Info?.GetPrestigeLevel(PrestigeGameModes.Pve) ?? 0;

        return (quest.Conditions?.AvailableForStart ?? [])
            .Where(condition => condition.ConditionType == "PrestigeLevel")
            .All(condition =>
                condition.CompareMethod switch
                {
                    ">=" => prestigeLevel >= condition.Value,
                    ">" => prestigeLevel > condition.Value,
                    "<=" => prestigeLevel <= condition.Value,
                    "<" => prestigeLevel < condition.Value,
                    _ => prestigeLevel == condition.Value,
                }
            );
    }
}
