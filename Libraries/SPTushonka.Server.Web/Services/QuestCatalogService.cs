using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Web.Models.Profiles;
using SPTarkov.Server.Web.Utils;

namespace SPTarkov.Server.Web.Services;

/// <summary>
///     Read only quest data for the quest editor, including quests and traders that mods add. Story tasks and hidden
///     helper quests are left out
/// </summary>
[Injectable(InjectionType.Singleton)]
public class QuestCatalogService(
    TemplateTable templateTable,
    TradersTable tradersTable,
    ItemHelper itemHelper,
    InventoryHelper inventoryHelper,
    LocaleService localeService,
    ImageRouterService imageRouterService
)
{
    // Only these finish conditions count up to a number
    private static readonly HashSet<string> CountedConditions =
    [
        "CounterCreator",
        "HandoverItem",
        "FindItem",
        "LeaveItemAtLocation",
        "WeaponAssembly",
        "SellItemToTrader",
    ];

    private IReadOnlyDictionary<string, QuestInfo>? _quests;

    public IReadOnlyDictionary<string, QuestInfo> Quests
    {
        get { return _quests ??= Build(); }
    }

    public QuestTraderInfo Trader(string traderId)
    {
        var traderBase = MongoId.IsValidMongoId(traderId) ? tradersTable.GetTrader(new MongoId(traderId))?.Base : null;
        var name = localeService.GetLocaleDb().GetValueOrDefault($"{traderId} Nickname") ?? traderBase?.Nickname ?? traderId;
        return new QuestTraderInfo(traderId, name, traderBase?.Avatar);
    }

    private Dictionary<string, QuestInfo> Build()
    {
        var locale = QuestTexts.AddTo(localeService.GetLocaleDb(), templateTable.Quests.Values, localeService.GetDesiredGameLocale());
        var unlocks = new Dictionary<string, List<string>>();
        List<Quest> quests = [];
        foreach (var quest in templateTable.Quests.Values)
        {
            if (IsInternal(quest, locale))
            {
                continue;
            }

            quests.Add(quest);
            foreach (var need in Needs(quest))
            {
                if (!unlocks.TryGetValue(need, out var list))
                {
                    list = [];
                    unlocks[need] = list;
                }

                list.Add(quest.Id.ToString());
            }
        }

        return quests.ToDictionary(
            quest => quest.Id.ToString(),
            quest => new QuestInfo(
                quest.Id.ToString(),
                Name(quest, locale),
                quest.TraderId.ToString(),
                Location(quest.Location, locale),
                (int)(quest.Conditions.AvailableForStart?.FirstOrDefault(condition => condition.ConditionType == "Level")?.Value ?? 1),
                string.IsNullOrWhiteSpace(quest.Image) ? null : quest.Image.TrimStart('/'),
                quest.Side,
                Objectives(quest, locale),
                Rewards(quest, locale),
                Needs(quest).ToList(),
                unlocks.GetValueOrDefault(quest.Id.ToString()) ?? []
            )
        );
    }

    private static bool IsInternal(Quest quest, Dictionary<string, string> locale)
    {
        // A helper quest has a blank name. A mod quest without a translation has no name entry at all
        return quest.IsStoryQuest == true
            || quest.NotDisplayedQuest == true
            || (locale.TryGetValue($"{quest.Id} name", out var name) && string.IsNullOrWhiteSpace(name));
    }

    private static string Name(Quest quest, Dictionary<string, string> locale)
    {
        var name = locale.GetValueOrDefault($"{quest.Id} name");
        if (string.IsNullOrWhiteSpace(name))
        {
            name = quest.Name;
        }

        return string.IsNullOrWhiteSpace(name) ? quest.Id.ToString() : name;
    }

    private static string Location(string? location, Dictionary<string, string> locale)
    {
        if (string.IsNullOrWhiteSpace(location) || location == "any")
        {
            return string.Empty;
        }

        return locale.GetValueOrDefault($"{location} Name") ?? location;
    }

    private static IEnumerable<string> Needs(Quest quest)
    {
        return (quest.Conditions.AvailableForStart ?? [])
            .Where(condition => condition.ConditionType == "Quest")
            .SelectMany(condition => condition.Target?.List ?? (condition.Target?.Item is string target ? [target] : []))
            .Distinct();
    }

    private static List<QuestObjectiveInfo> Objectives(Quest quest, Dictionary<string, string> locale)
    {
        return (quest.Conditions.AvailableForFinish ?? [])
            .Select(condition =>
            {
                var text = locale.GetValueOrDefault(condition.Id.ToString());
                var target = CountedConditions.Contains(condition.ConditionType) ? Math.Max(1, (int)(condition.Value ?? 1)) : 1;
                return new QuestObjectiveInfo(
                    condition.Id.ToString(),
                    string.IsNullOrWhiteSpace(text) ? condition.ConditionType : text,
                    condition.ConditionType,
                    target
                );
            })
            .ToList();
    }

    private QuestRewardInfo Rewards(Quest quest, Dictionary<string, string> locale)
    {
        var success = quest.Rewards?.GetValueOrDefault("Success") ?? [];
        var experience = (int)success.Where(reward => reward.Type == RewardType.Experience).Sum(reward => reward.Value ?? 0);
        var standing = success
            .Where(reward => reward.Type == RewardType.TraderStanding && reward.Target != null)
            .GroupBy(reward => reward.Target!)
            .Select(group => new QuestStandingReward(group.Key, Math.Round(group.Sum(reward => reward.Value ?? 0), 2)))
            .ToList();
        var items = success
            .Where(reward => reward.Type == RewardType.Item && reward.Items?.Count > 0)
            .Select(reward => RewardItem(reward, locale))
            .ToList();
        var offers = success.Count(reward => reward.Type == RewardType.AssortmentUnlock);
        return new QuestRewardInfo(experience, standing, items, offers);
    }

    private QuestItemReward RewardItem(Reward reward, Dictionary<string, string> locale)
    {
        var root = reward.Items!.First();
        var template = itemHelper.GetItem(root.Template).Value;
        var (width, height) = inventoryHelper.GetItemSize(root.Template, root.Id, reward.Items!);
        var name = locale.GetValueOrDefault($"{root.Template} Name") ?? template?.Name ?? root.Template.ToString();
        var shortName = locale.GetValueOrDefault($"{root.Template} ShortName") ?? string.Empty;
        var count = (int)Math.Max(1, reward.Value ?? root.Upd?.StackObjectsCount ?? 1);
        var icon = imageRouterService.ExistsByKey($"/files/items/{root.Template}") ? $"files/items/{root.Template}.png" : null;
        return new QuestItemReward(name, shortName, icon, count, width, height, template?.Properties?.BackgroundColor ?? "default");
    }
}
