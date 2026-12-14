using System.Globalization;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Web.Models.Database;

namespace SPTarkov.Server.Web.Services.DatabaseBrowser;

public partial class DatabaseBrowserService
{
    private static readonly HashSet<string> _itemConditionTypes =
    [
        "HandoverItem",
        "FindItem",
        "LeaveItemAtLocation",
        "PlaceBeacon",
        "SellItemToTrader",
        "WeaponAssembly",
    ];

    private List<DatabaseDetailValue> BuildConditionValues(IEnumerable<QuestCondition>? conditions, Dictionary<string, string> locale)
    {
        return (conditions ?? [])
            .OrderBy(condition => condition.Index ?? 0)
            .Select(condition => BuildConditionValue(condition, locale))
            .ToList();
    }

    private DatabaseDetailValue BuildConditionValue(QuestCondition condition, Dictionary<string, string> locale)
    {
        var targets = GetConditionTargets(condition);
        var link = targets.Count == 1 ? Resolve(targets[0]) : Resolve(GetConditionAreaId(condition));
        var text = GetLocaleValue(locale, condition.Id.ToString(), string.Empty);

        if (string.IsNullOrWhiteSpace(text))
        {
            text = DescribeCondition(condition, targets);
        }
        else if (_itemConditionTypes.Contains(condition.ConditionType) && condition.Value > 1)
        {
            // The locale text of these conditions does not mention the count
            text = $"{text} (×{FormatNumber(condition.Value)})";
        }

        return new DatabaseDetailValue(condition.ConditionType, text, Link: link);
    }

    private string DescribeCondition(QuestCondition condition, List<string> targets)
    {
        var compare = GetNonEmptyValue(condition.CompareMethod, ">=");
        var value = FormatNumber(condition.Value);
        var names = string.Join(", ", targets.Select(GetName));

        if (_itemConditionTypes.Contains(condition.ConditionType))
        {
            var foundInRaid = condition.OnlyFoundInRaid == true ? " (found in raid)" : string.Empty;
            return $"{condition.ConditionType} {value} × {names}{foundInRaid}";
        }

        return condition.ConditionType switch
        {
            "Quest" => $"{names} is {GetQuestStatusesLabel(condition)}"
                + (condition.AvailableAfter > 0 ? $", then wait {FormatDuration(condition.AvailableAfter.Value)}" : string.Empty),
            "Level" => $"Level {compare} {value}",
            "TraderLoyalty" => $"{names} loyalty {compare} {value}",
            "TraderStanding" => $"{names} standing {compare} {value}",
            "Skill" => $"{names} skill {compare} {value}",
            "HideoutArea" => $"{GetName(GetConditionAreaId(condition))} level {compare} {value}",
            "CounterCreator" => $"{value} × {GetCounterLabel(condition)}",
            _ => string.Join(
                " ",
                new[] { condition.ConditionType, names, condition.Value is null ? string.Empty : $"{compare} {value}" }.Where(part =>
                    !string.IsNullOrWhiteSpace(part)
                )
            ),
        };
    }

    private string? GetConditionAreaId(QuestCondition condition)
    {
        return condition.AreaType is null ? null : GetAreaIdsByType().GetValueOrDefault((int)condition.AreaType.Value);
    }

    private static string GetCounterLabel(QuestCondition condition)
    {
        var counterTypes = condition.Counter?.Conditions?.Select(counter => counter.ConditionType).Distinct().ToList() ?? [];
        return counterTypes.Count == 0 ? "counter" : string.Join(", ", counterTypes);
    }

    private static string GetQuestStatusesLabel(QuestCondition condition)
    {
        var statuses = condition.Status?.Select(status => status.ToString()).ToList() ?? [];
        return statuses.Count == 0 ? "complete" : string.Join(" or ", statuses);
    }

    private List<DatabaseDetailValue> BuildRewardValues(IEnumerable<Reward>? rewards)
    {
        return (rewards ?? []).OrderBy(reward => reward.Index ?? 0).Select(BuildRewardValue).ToList();
    }

    private DatabaseDetailValue BuildRewardValue(Reward reward)
    {
        var type = reward.Type?.ToString() ?? "Unknown";
        var itemTemplate = reward.Items?.FirstOrDefault()?.Template.ToString();
        var traderId = reward.TraderId?.String ?? reward.Target;
        var value = FormatNumber(reward.Value);

        return reward.Type switch
        {
            RewardType.Experience => new DatabaseDetailValue(type, $"{value} experience"),
            RewardType.Item => new DatabaseDetailValue(
                type,
                $"{FormatNumber(reward.Value ?? reward.Items?.FirstOrDefault()?.Upd?.StackObjectsCount ?? 1)} × {GetName(itemTemplate)}"
                    + (reward.FindInRaid == true ? " (found in raid)" : string.Empty),
                Link: Resolve(itemTemplate)
            ),
            RewardType.TraderStanding => new DatabaseDetailValue(
                type,
                $"{GetName(reward.Target)} standing {(reward.Value >= 0 ? "+" : string.Empty)}{value}",
                Link: Resolve(reward.Target)
            ),
            RewardType.TraderUnlock => new DatabaseDetailValue(type, $"Unlocks {GetName(reward.Target)}", Link: Resolve(reward.Target)),
            RewardType.AssortmentUnlock => new DatabaseDetailValue(
                type,
                $"Unlocks {GetName(itemTemplate)} at {GetName(traderId)} LL{reward.LoyaltyLevel ?? 1}",
                Link: Resolve(itemTemplate)
            ),
            RewardType.ProductionScheme => new DatabaseDetailValue(
                type,
                $"Unlocks the {GetName(itemTemplate)} craft",
                Link: Resolve(itemTemplate)
            ),
            RewardType.Skill => new DatabaseDetailValue(type, $"{reward.Target} skill +{value}"),
            RewardType.StashRows => new DatabaseDetailValue(type, $"+{value} stash rows"),
            RewardType.Achievement
            or RewardType.CustomizationDirect
            or RewardType.CustomizationOffer
            or RewardType.Pockets
            or RewardType.Quest => new DatabaseDetailValue(type, GetName(reward.Target), Link: Resolve(reward.Target)),
            _ => new DatabaseDetailValue(
                type,
                string.Join(
                    " ",
                    new[] { GetName(reward.Target), reward.Value is null ? string.Empty : value }.Where(part =>
                        !string.IsNullOrWhiteSpace(part)
                    )
                )
            ),
        };
    }

    private static string FormatNumber(double? value)
    {
        return value is null ? "1" : value.Value.ToString("#,0.##", CultureInfo.CurrentCulture);
    }

    private static string FormatDuration(double seconds)
    {
        var duration = TimeSpan.FromSeconds(seconds);
        return duration.TotalHours >= 1 ? $"{duration.TotalHours:0.#} h" : $"{duration.TotalMinutes:0} min";
    }
}
