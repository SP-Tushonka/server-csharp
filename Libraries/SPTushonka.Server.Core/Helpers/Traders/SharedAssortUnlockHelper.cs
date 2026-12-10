using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace SPTarkov.Server.Core.Helpers.Traders;

/// <summary>
///     Finds quests that unlock a trader offer linked to another quest. questassort links each offer to one quest,
///     so a second quest rewarding the same item at the same loyalty level would otherwise never unlock it
/// </summary>
[Injectable(InjectionType.Singleton)]
public class SharedAssortUnlockHelper(TradersTable traderTable, TemplateTable templateTable, QuestConfig questConfig)
{
    private static readonly HashSet<MongoId> NoQuests = [];
    private static readonly List<SharedUnlock> NoUnlocks = [];

    /// <summary>
    ///     Quests that also unlock an offer, keyed by the quest the offer is linked to
    /// </summary>
    protected Dictionary<MongoId, HashSet<MongoId>> SharingQuests
    {
        get { return field ??= HydrateSharingQuests(); }
    }

    /// <summary>
    ///     Get the quests that unlock the same offers as a quest
    /// </summary>
    /// <param name="questId">Quest an offer is linked to in questassort</param>
    /// <returns>Other quests that unlock those offers with the same quest status</returns>
    public IReadOnlySet<MongoId> GetSharingQuests(MongoId questId)
    {
        return SharingQuests.GetValueOrDefault(questId, NoQuests);
    }

    /// <summary>
    ///     Quests that unlock an offer linked to another quest, keyed by offer, each with the statuses it unlocks in
    /// </summary>
    protected Dictionary<MongoId, List<SharedUnlock>> OfferUnlocks
    {
        get { return field ??= HydrateOfferUnlocks(); }
    }

    /// <summary>
    ///     Get the other quests that unlock an offer. A quest can unlock it with a different status than the linked quest
    /// </summary>
    /// <param name="offerId">Trader offer</param>
    /// <returns>Quests that reward the offer, with the quest statuses that show it</returns>
    public IReadOnlyList<SharedUnlock> GetOfferUnlocks(MongoId offerId)
    {
        return OfferUnlocks.GetValueOrDefault(offerId, NoUnlocks);
    }

    /// <summary>
    ///     Find every quest whose assort unlock reward matches an offer that questassort links to a different quest
    /// </summary>
    /// <returns>Unlocking quests keyed by offer</returns>
    protected Dictionary<MongoId, List<SharedUnlock>> HydrateOfferUnlocks()
    {
        var result = new Dictionary<MongoId, List<SharedUnlock>>();
        foreach (var (traderId, trader) in traderTable)
        {
            if (trader?.Assort?.Items is null || trader.Assort.LoyalLevelItems is null || trader.QuestAssort is null)
            {
                continue;
            }

            var assort = trader.Assort;
            var offers = assort
                .Items.Where(item => item.ParentId == "hideout" && assort.LoyalLevelItems.ContainsKey(item.Id))
                .ToLookup(item => new OfferKey(item.Template, assort.LoyalLevelItems[item.Id]), item => item.Id);
            var linkedQuests = trader.QuestAssort.Values.SelectMany(links => links).ToLookup(link => link.Key, link => link.Value);

            foreach (var quest in templateTable.Quests.Values)
            {
                if (quest.Rewards is null)
                {
                    continue;
                }

                foreach (var (status, rewards) in quest.Rewards)
                {
                    var statuses = UnlockingStatuses(status);
                    foreach (var reward in rewards)
                    {
                        if (
                            statuses is null
                            || reward.Type != RewardType.AssortmentUnlock
                            || reward.TraderId?.ToString() != traderId.ToString()
                            || reward.Items is null
                            || reward.Items.Count == 0
                        )
                        {
                            continue;
                        }

                        var matches = offers[new OfferKey(reward.Items[0].Template, reward.LoyaltyLevel ?? 0)].ToList();
                        if (matches.Any(offerId => linkedQuests[offerId].Contains(quest.Id)))
                        {
                            continue;
                        }

                        foreach (var offerId in matches.Where(offerId => linkedQuests[offerId].Any()))
                        {
                            if (!result.TryGetValue(offerId, out var unlocks))
                            {
                                unlocks = [];
                                result[offerId] = unlocks;
                            }

                            unlocks.Add(new SharedUnlock(quest.Id, statuses));
                        }
                    }
                }
            }
        }

        return result;
    }

    // An offer unlocked by starting a quest stays visible once the quest is ready to hand in or handed in
    private static HashSet<QuestStatusEnum>? UnlockingStatuses(string rewardStatus)
    {
        return rewardStatus.ToLowerInvariant() switch
        {
            "started" => [QuestStatusEnum.Started, QuestStatusEnum.AvailableForFinish, QuestStatusEnum.Success],
            "success" => [QuestStatusEnum.Success],
            "fail" => [QuestStatusEnum.Fail],
            _ => null,
        };
    }

    /// <summary>
    ///     Combine the configured shared unlocks with the ones found in quest rewards
    /// </summary>
    /// <returns>Sharing quests keyed by the linked quest</returns>
    protected Dictionary<MongoId, HashSet<MongoId>> HydrateSharingQuests()
    {
        var result = new Dictionary<MongoId, HashSet<MongoId>>();
        foreach (var (questId, sharingQuests) in questConfig.SharedAssortUnlocks)
        {
            GetOrAdd(result, questId).UnionWith(sharingQuests);
        }

        foreach (var (traderId, trader) in traderTable)
        {
            if (trader?.Assort?.Items is null || trader.Assort.LoyalLevelItems is null || trader.QuestAssort is null)
            {
                continue;
            }

            AddSharingQuests(result, traderId, trader.Assort, trader.QuestAssort);
        }

        return result;
    }

    /// <summary>
    ///     Add every quest whose assort unlock reward matches an offer linked to a different quest
    /// </summary>
    /// <param name="result">Sharing quests keyed by the linked quest</param>
    /// <param name="traderId">Trader the offers belong to</param>
    /// <param name="assort">Trader offers</param>
    /// <param name="questAssort">Offer to quest links keyed by unlock status</param>
    protected void AddSharingQuests(
        Dictionary<MongoId, HashSet<MongoId>> result,
        MongoId traderId,
        TraderAssort assort,
        Dictionary<string, Dictionary<MongoId, MongoId>> questAssort
    )
    {
        // Reward targets name offer ids from before the offers were re-keyed, so offers are matched by item and loyalty level
        var offers = assort
            .Items.Where(item => item.ParentId == "hideout" && assort.LoyalLevelItems.ContainsKey(item.Id))
            .ToLookup(item => new OfferKey(item.Template, assort.LoyalLevelItems[item.Id]), item => item.Id);

        foreach (var quest in templateTable.Quests.Values)
        {
            if (quest.Rewards is null)
            {
                continue;
            }

            foreach (var (status, rewards) in quest.Rewards)
            {
                if (!questAssort.TryGetValue(status.ToLowerInvariant(), out var links))
                {
                    continue;
                }

                foreach (var reward in rewards)
                {
                    if (
                        reward.Type != RewardType.AssortmentUnlock
                        || reward.TraderId?.ToString() != traderId.ToString()
                        || reward.Items is null
                        || reward.Items.Count == 0
                    )
                    {
                        continue;
                    }

                    var matches = offers[new OfferKey(reward.Items[0].Template, reward.LoyaltyLevel ?? 0)].ToList();
                    if (matches.Any(offerId => links.TryGetValue(offerId, out var linkedQuest) && linkedQuest == quest.Id))
                    {
                        continue;
                    }

                    foreach (var offerId in matches)
                    {
                        if (links.TryGetValue(offerId, out var linkedQuest))
                        {
                            GetOrAdd(result, linkedQuest).Add(quest.Id);
                        }
                    }
                }
            }
        }
    }

    private static HashSet<MongoId> GetOrAdd(Dictionary<MongoId, HashSet<MongoId>> result, MongoId questId)
    {
        if (!result.TryGetValue(questId, out var quests))
        {
            quests = [];
            result[questId] = quests;
        }

        return quests;
    }

    private readonly record struct OfferKey(MongoId Template, int LoyaltyLevel);
}

/// <summary>
///     A quest that unlocks a trader offer questassort links to another quest
/// </summary>
/// <param name="QuestId">Quest that rewards the offer</param>
/// <param name="Statuses">Quest statuses that show the offer</param>
public record SharedUnlock(MongoId QuestId, HashSet<QuestStatusEnum> Statuses);
