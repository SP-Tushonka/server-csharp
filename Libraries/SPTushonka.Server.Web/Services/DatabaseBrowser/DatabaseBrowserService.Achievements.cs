using System.Globalization;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Web.Models.Database;
using Color = MudBlazor.Color;

namespace SPTarkov.Server.Web.Services.DatabaseBrowser;

public partial class DatabaseBrowserService
{
    private DatabaseTableDefinition BuildAchievementsTable()
    {
        var customAchievementIds = templateTable
            .CustomAchievements.Select(achievement => achievement.Id.ToString())
            .ToHashSet(StringComparer.Ordinal);
        var achievements = templateTable.Achievements.Where(achievement => !customAchievementIds.Contains(achievement.Id.ToString()));

        return BuildAchievementTable(
            AchievementsTableId,
            "Achievements",
            "Base achievement templates, rarity, visibility, conditions, rewards, and source properties.",
            "matching achievements",
            achievements
        );
    }

    private DatabaseTableDefinition BuildCustomAchievementsTable()
    {
        return BuildAchievementTable(
            CustomAchievementsTableId,
            "Custom achievements",
            "Custom achievement templates, rarity, visibility, conditions, rewards, and source properties.",
            "matching custom achievements",
            templateTable.CustomAchievements
        );
    }

    private DatabaseTableDefinition BuildAchievementTable(
        string tableId,
        string name,
        string description,
        string resultLabel,
        IEnumerable<Achievement> achievements
    )
    {
        var locale = GetLocale();
        var rows = achievements.Select(achievement => BuildAchievementRow(achievement, locale)).OrderBy(row => row.Title).ToList();

        var filters = new List<DatabaseTableFilter>
        {
            new(
                "rarity",
                "Rarity",
                "All rarities",
                BuildFilterOptions(
                    rows,
                    row => row.Values.GetValueOrDefault("rarity", string.Empty),
                    row => row.Values.GetValueOrDefault("rarity", string.Empty)
                ),
                row => row.Values.GetValueOrDefault("rarity", string.Empty)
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
            new(
                "hidden",
                "Visibility",
                "All visibility",
                BuildFilterOptions(
                    rows,
                    row => row.Values.GetValueOrDefault("hidden", string.Empty),
                    row => row.Values.GetValueOrDefault("visibility", string.Empty)
                ),
                row => row.Values.GetValueOrDefault("hidden", string.Empty)
            ),
        };

        return new DatabaseTableDefinition(
            tableId,
            name,
            description,
            resultLabel,
            [
                new DatabaseTableColumn("Name", row => row.Title, IsPrimary: true),
                new DatabaseTableColumn("Rarity", row => row.Values.GetValueOrDefault("rarity", string.Empty)),
                new DatabaseTableColumn("Side", row => row.Values.GetValueOrDefault("side", string.Empty)),
                new DatabaseTableColumn("Visibility", row => row.Values.GetValueOrDefault("visibility", string.Empty)),
                new DatabaseTableColumn("Conditions", row => row.Values.GetValueOrDefault("conditionCount", string.Empty))
                {
                    IsNumber = true,
                },
                new DatabaseTableColumn("Rewards", row => row.Values.GetValueOrDefault("rewardCount", string.Empty)) { IsNumber = true },
                new DatabaseTableColumn("Index", row => row.Values.GetValueOrDefault("index", string.Empty)) { IsNumber = true },
                new DatabaseTableColumn("Id", row => row.Id, IsMono: true),
            ],
            filters,
            [
                new DatabaseStat(name, rows.Count.ToString("N0", CultureInfo.CurrentCulture)),
                new DatabaseStat(
                    "Hidden",
                    rows.Count(row => row.Values.GetValueOrDefault("hidden", string.Empty) == "true")
                        .ToString("N0", CultureInfo.CurrentCulture)
                ),
                new DatabaseStat("Locale", LocaleName),
            ],
            rows
        );
    }

    private DatabaseRow BuildAchievementRow(Achievement achievement, Dictionary<string, string> locale)
    {
        var id = achievement.Id.ToString();
        var title = GetAchievementTitle(achievement, locale);
        var description = GetLocaleValue(locale, $"{id} description", "No description available.");
        var rarity = GetNonEmptyValue(achievement.Rarity, "Unknown");
        var side = GetNonEmptyValue(achievement.Side, "Any");
        var visibility = achievement.Hidden ? "Hidden" : "Visible";
        var conditions = achievement.Conditions;
        var conditionCount =
            (conditions?.Started?.Count ?? 0)
            + (conditions?.AvailableForStart?.Count ?? 0)
            + (conditions?.AvailableForFinish?.Count ?? 0)
            + (conditions?.Success?.Count ?? 0)
            + (conditions?.Fail?.Count ?? 0);
        var rewards = achievement.Rewards?.ToList() ?? [];
        var propertySource = new DatabaseRowProperties(() => jsonUtil.Serialize(achievement, indented: true) ?? "{}");

        var values = new Dictionary<string, string>
        {
            ["conditionCount"] = conditionCount.ToString("N0", CultureInfo.CurrentCulture),
            ["hidden"] = achievement.Hidden.ToString().ToLowerInvariant(),
            ["index"] = achievement.Index.ToString("N0", CultureInfo.CurrentCulture),
            ["rarity"] = rarity,
            ["rewardCount"] = rewards.Count.ToString("N0", CultureInfo.CurrentCulture),
            ["side"] = side,
            ["visibility"] = visibility,
        };

        var sections = new List<DatabaseDetailSection>
        {
            new(
                "Achievement",
                [
                    new DatabaseDetailValue("Index", achievement.Index.ToString("N0", CultureInfo.CurrentCulture)),
                    new DatabaseDetailValue("Rarity", rarity),
                    new DatabaseDetailValue("Side", side),
                    new DatabaseDetailValue("Visibility", visibility),
                    new DatabaseDetailValue("Show progress", GetBoolLabel(achievement.ShowProgress)),
                    new DatabaseDetailValue("Show conditions", GetBoolLabel(achievement.ShowConditions)),
                    new DatabaseDetailValue("Progress bar", GetBoolLabel(achievement.ProgressBarEnabled)),
                    new DatabaseDetailValue("Notifications", GetBoolLabel(achievement.ShowNotificationsInGame)),
                ]
            ),
            new("Requirements", BuildConditionValues(conditions?.AvailableForStart, locale), IsList: true),
            new("Conditions", BuildConditionValues(conditions?.AvailableForFinish, locale), IsList: true),
            new("Fails when", BuildConditionValues(conditions?.Fail, locale), IsList: true),
            new("Rewards", BuildRewardValues(rewards), IsList: true),
        };

        var chips = new List<DatabaseChip>
        {
            new(rarity, Color.Warning),
            new(side, Color.Info),
            new(visibility, achievement.Hidden ? Color.Secondary : Color.Success),
        };

        return new DatabaseRow(
            id,
            title,
            rarity,
            description,
            values,
            sections,
            chips,
            propertySource,
            string.Join(" ", id, title, description, rarity, side, visibility, achievement.AssetPath)
        )
        {
            ImageUrl = achievement.ImageUrl,
        };
    }
}
