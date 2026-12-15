using System.Globalization;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Web.Models.Database;
using SPTarkov.Server.Web.Utils;
using Color = MudBlazor.Color;

namespace SPTarkov.Server.Web.Services.DatabaseBrowser;

public partial class DatabaseBrowserService
{
    private DatabaseTableDefinition BuildQuestsTable()
    {
        var locale = QuestTexts.AddTo(GetLocale(), templateTable.Quests.Values, LocaleName);

        var rows = templateTable.Quests.Values.Select(quest => BuildQuestRow(quest, locale)).OrderBy(row => row.Title).ToList();

        var filters = new List<DatabaseTableFilter>
        {
            new(
                "trader",
                "Trader",
                "All traders",
                BuildFilterOptions(
                    rows,
                    row => row.Values.GetValueOrDefault("traderId", string.Empty),
                    row => row.Values.GetValueOrDefault("trader", string.Empty)
                ),
                row => row.Values.GetValueOrDefault("traderId", string.Empty)
            ),
            new(
                "type",
                "Quest type",
                "All quest types",
                BuildFilterOptions(
                    rows,
                    row => row.Values.GetValueOrDefault("type", string.Empty),
                    row => row.Values.GetValueOrDefault("type", string.Empty)
                ),
                row => row.Values.GetValueOrDefault("type", string.Empty)
            ),
            new(
                "location",
                "Location",
                "All locations",
                BuildFilterOptions(
                    rows,
                    row => row.Values.GetValueOrDefault("location", string.Empty),
                    row => row.Values.GetValueOrDefault("location", string.Empty)
                ),
                row => row.Values.GetValueOrDefault("location", string.Empty)
            ),
            new(
                "side",
                "Side",
                "All sides",
                BuildFilterOptions(
                    rows,
                    row => row.Values.GetValueOrDefault("side", string.Empty),
                    row => row.Values.GetValueOrDefault("side", string.Empty)
                ),
                row => row.Values.GetValueOrDefault("side", string.Empty)
            ),
        };

        return new DatabaseTableDefinition(
            QuestsTableId,
            "Quests",
            "Quest templates, traders, locations, conditions, rewards, and full source properties.",
            "matching quests",
            [
                new DatabaseTableColumn("Name", row => row.Title, IsPrimary: true),
                new DatabaseTableColumn("Trader", row => row.Values.GetValueOrDefault("trader", string.Empty)),
                new DatabaseTableColumn("Type", row => row.Values.GetValueOrDefault("type", string.Empty)),
                new DatabaseTableColumn("Location", row => row.Values.GetValueOrDefault("location", string.Empty)),
                new DatabaseTableColumn("Side", row => row.Values.GetValueOrDefault("side", string.Empty)),
                new DatabaseTableColumn("Objectives", row => row.Values.GetValueOrDefault("finishConditions", string.Empty))
                {
                    IsNumber = true,
                },
                new DatabaseTableColumn("Rewards", row => row.Values.GetValueOrDefault("rewards", string.Empty)) { IsNumber = true },
                new DatabaseTableColumn("Id", row => row.Id, IsMono: true),
            ],
            filters,
            [
                new DatabaseStat("Quests", rows.Count.ToString("N0", CultureInfo.CurrentCulture)),
                new DatabaseStat(
                    "Traders",
                    rows.Select(row => row.Values.GetValueOrDefault("traderId", string.Empty))
                        .Where(value => !string.IsNullOrWhiteSpace(value))
                        .Distinct(StringComparer.Ordinal)
                        .Count()
                        .ToString("N0", CultureInfo.CurrentCulture)
                ),
                new DatabaseStat("Locale", LocaleName),
            ],
            rows
        );
    }

    private DatabaseRow BuildQuestRow(Quest quest, Dictionary<string, string> locale)
    {
        var id = quest.Id.ToString();
        var traderId = quest.TraderId.ToString();
        var trader = GetName(traderId);
        var title = GetQuestTitle(quest, locale);
        var description = GetLocaleValue(locale, $"{id} description", "No description available.");
        var type = quest.Type.ToString();
        var location = GetQuestLocationLabel(quest.Location);
        var side = GetNonEmptyValue(quest.Side, "Any");
        var conditions = quest.Conditions;
        var rewards = quest.Rewards ?? [];
        var rewardCount = rewards.Values.Sum(rewardList => rewardList.Count);
        var propertySource = new DatabaseRowProperties(() => jsonUtil.Serialize(quest, indented: true) ?? "{}");

        var values = new Dictionary<string, string>
        {
            ["finishConditions"] = (conditions.AvailableForFinish?.Count ?? 0).ToString("N0", CultureInfo.CurrentCulture),
            ["location"] = location,
            ["rewards"] = rewardCount.ToString("N0", CultureInfo.CurrentCulture),
            ["side"] = side,
            ["trader"] = trader,
            ["traderId"] = traderId,
            ["type"] = type,
        };

        var sections = new List<DatabaseDetailSection>
        {
            new(
                "Quest",
                [
                    new DatabaseDetailValue("Trader", trader, Link: Resolve(traderId)),
                    new DatabaseDetailValue("Location", location, Link: Resolve(quest.Location)),
                    new DatabaseDetailValue("Type", type),
                    new DatabaseDetailValue("Side", side),
                    new DatabaseDetailValue("Restartable", GetBoolLabel(quest.Restartable)),
                    new DatabaseDetailValue("Instant complete", GetBoolLabel(quest.InstantComplete)),
                    new DatabaseDetailValue("Secret", GetBoolLabel(quest.SecretQuest)),
                    new DatabaseDetailValue("Key quest", GetBoolLabel(quest.IsKey)),
                ]
            ),
            new("Requirements", BuildConditionValues(conditions.AvailableForStart, locale), IsList: true),
            new("Objectives", BuildConditionValues(conditions.AvailableForFinish, locale), IsList: true),
            new("Fails when", BuildConditionValues(conditions.Fail, locale), IsList: true),
            new("Start rewards", BuildRewardValues(rewards.GetValueOrDefault("Started")), IsList: true),
            new("Rewards", BuildRewardValues(rewards.GetValueOrDefault("Success")), IsList: true),
            new("Fail penalties", BuildRewardValues(rewards.GetValueOrDefault("Fail")), IsList: true),
        };

        var chips = new List<DatabaseChip> { new(type, Color.Warning), new(trader, Color.Info), new(side, Color.Success) };

        return new DatabaseRow(
            id,
            title,
            trader,
            description,
            values,
            sections,
            chips,
            propertySource,
            string.Join(" ", id, title, description, quest.Name, type, trader, traderId, location, side)
        )
        {
            ImageUrl = quest.Image,
        };
    }

    private static string GetQuestTitle(Quest quest, Dictionary<string, string> locale)
    {
        var id = quest.Id.ToString();
        return GetLocaleValue(locale, $"{id} name", GetNonEmptyValue(quest.Name, id));
    }

    private string GetQuestLocationLabel(string? location)
    {
        if (string.IsNullOrWhiteSpace(location) || location.Equals("any", StringComparison.OrdinalIgnoreCase))
        {
            return "Any location";
        }

        return GetName(location);
    }
}
