using System.Globalization;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Web.Models.Database;
using Color = MudBlazor.Color;

namespace SPTarkov.Server.Web.Services.DatabaseBrowser;

public partial class DatabaseBrowserService
{
    private DatabaseTableDefinition BuildHideoutAreasTable()
    {
        var locale = GetLocale();
        var rows = GetHideoutAreas().Select(area => BuildHideoutAreaRow(area, locale)).OrderBy(row => row.Title).ToList();

        return new DatabaseTableDefinition(
            HideoutAreasTableId,
            "Hideout areas",
            "Hideout areas with the requirements, construction times and bonuses of every level.",
            "matching hideout areas",
            [
                new DatabaseTableColumn("Name", row => row.Title, IsPrimary: true),
                new DatabaseTableColumn("Type", row => row.Values.GetValueOrDefault("type", string.Empty)),
                new DatabaseTableColumn("Levels", row => row.Values.GetValueOrDefault("levels", string.Empty)) { IsNumber = true },
                new DatabaseTableColumn("Crafts", row => row.Values.GetValueOrDefault("crafts", string.Empty)) { IsNumber = true },
                new DatabaseTableColumn("Enabled", row => row.Values.GetValueOrDefault("enabled", string.Empty)),
                new DatabaseTableColumn("Id", row => row.Id, IsMono: true),
            ],
            [],
            [new DatabaseStat("Areas", rows.Count.ToString("N0", CultureInfo.CurrentCulture)), new DatabaseStat("Locale", LocaleName)],
            rows
        );
    }

    private DatabaseRow BuildHideoutAreaRow(HideoutArea area, Dictionary<string, string> locale)
    {
        var id = area.Id.ToString();
        var title = GetAreaName(area.Type, locale);
        var type = area.Type?.ToString() ?? "n/a";
        var stages = (area.Stages ?? [])
            .Where(stage => int.TryParse(stage.Key, out var level) && level > 0)
            .OrderBy(stage => int.Parse(stage.Key, CultureInfo.InvariantCulture))
            .ToList();
        var craftCount = (hideoutTable.Production.Recipes ?? []).Count(recipe => recipe.AreaType == area.Type);
        var propertySource = new DatabaseRowProperties(() => jsonUtil.Serialize(area, indented: true) ?? "{}");

        var sections = new List<DatabaseDetailSection>
        {
            new(
                "Area",
                [
                    new DatabaseDetailValue("Type", type),
                    new DatabaseDetailValue("Levels", stages.Count.ToString("N0", CultureInfo.CurrentCulture)),
                    new DatabaseDetailValue("Crafts", craftCount.ToString("N0", CultureInfo.CurrentCulture)),
                    new DatabaseDetailValue("Enabled", GetBoolLabel(area.IsEnabled)),
                    new DatabaseDetailValue("Needs fuel", GetBoolLabel(area.NeedsFuel)),
                    new DatabaseDetailValue("Crafts give experience", GetBoolLabel(area.CraftGivesExperience)),
                ]
            ),
        };

        foreach (var (level, stage) in stages)
        {
            var values = new List<DatabaseDetailValue>
            {
                new("Construction", stage.ConstructionTime > 0 ? FormatDuration(stage.ConstructionTime.Value) : "Instant"),
            };
            values.AddRange((stage.Requirements ?? []).Select(requirement => BuildStageRequirementValue(requirement, locale)));
            values.AddRange(
                (stage.Bonuses ?? []).Select(bonus => new DatabaseDetailValue(
                    "Bonus",
                    $"{bonus.Type} {FormatNumber(bonus.Value)}".Trim(),
                    Link: Resolve(bonus.TemplateId?.ToString())
                ))
            );

            sections.Add(new DatabaseDetailSection($"Level {level}", values, IsList: true));
        }

        return new DatabaseRow(
            id,
            title,
            type,
            GetLocaleValue(locale, $"hideout_area_{(int?)area.Type}_stage_1_description", "Hideout area."),
            new Dictionary<string, string>
            {
                ["crafts"] = craftCount.ToString("N0", CultureInfo.CurrentCulture),
                ["enabled"] = GetBoolLabel(area.IsEnabled),
                ["levels"] = stages.Count.ToString("N0", CultureInfo.CurrentCulture),
                ["type"] = type,
            },
            sections,
            [new DatabaseChip(type, Color.Warning)],
            propertySource,
            string.Join(" ", id, title, type)
        );
    }

    private DatabaseDetailValue BuildStageRequirementValue(StageRequirement requirement, Dictionary<string, string> locale)
    {
        var templateId = requirement.TemplateId.ToString();

        return requirement.Type switch
        {
            "Item" or "Tool" => new DatabaseDetailValue(
                requirement.Type,
                $"{FormatNumber(requirement.Count)} × {GetName(templateId)}"
                    + (requirement.IsFunctional == true ? " (functional)" : string.Empty),
                Link: Resolve(templateId)
            ),
            "Area" => new DatabaseDetailValue(
                "Area",
                $"{GetAreaName((HideoutAreas?)requirement.AreaType, locale)} level {requirement.RequiredLevel}",
                Link: Resolve(GetAreaIdsByType().GetValueOrDefault(requirement.AreaType ?? -1))
            ),
            "TraderLoyalty" => new DatabaseDetailValue(
                "Trader",
                $"{GetName(requirement.TraderId.ToString())} LL{requirement.LoyaltyLevel}",
                Link: Resolve(requirement.TraderId.ToString())
            ),
            "Skill" => new DatabaseDetailValue("Skill", $"{requirement.SkillName} level {requirement.SkillLevel}"),
            _ => new DatabaseDetailValue(GetNonEmptyValue(requirement.Type, "Requirement"), GetNonEmptyValue(templateId, "n/a")),
        };
    }

    private DatabaseTableDefinition BuildHideoutCraftsTable()
    {
        var locale = GetLocale();
        var rows = (hideoutTable.Production.Recipes ?? [])
            .Select(recipe => BuildHideoutCraftRow(recipe, locale))
            .OrderBy(row => row.Title)
            .ToList();

        var filters = new List<DatabaseTableFilter>
        {
            new(
                "area",
                "Area",
                "All areas",
                BuildFilterOptions(
                    rows,
                    row => row.Values.GetValueOrDefault("area", string.Empty),
                    row => row.Values.GetValueOrDefault("area", string.Empty)
                ),
                row => row.Values.GetValueOrDefault("area", string.Empty)
            ),
            new(
                "locked",
                "Unlock",
                "All crafts",
                BuildFilterOptions(
                    rows,
                    row => row.Values.GetValueOrDefault("locked", string.Empty),
                    row => row.Values.GetValueOrDefault("locked", string.Empty)
                ),
                row => row.Values.GetValueOrDefault("locked", string.Empty)
            ),
        };

        return new DatabaseTableDefinition(
            HideoutCraftsTableId,
            "Hideout crafts",
            "Hideout production recipes, what they need and what they make.",
            "matching crafts",
            [
                new DatabaseTableColumn("Product", row => row.Title, IsPrimary: true),
                new DatabaseTableColumn("Area", row => row.Values.GetValueOrDefault("area", string.Empty)),
                new DatabaseTableColumn("Count", row => row.Values.GetValueOrDefault("count", string.Empty)) { IsNumber = true },
                new DatabaseTableColumn("Time", row => row.Values.GetValueOrDefault("time", string.Empty)),
                new DatabaseTableColumn("Unlock", row => row.Values.GetValueOrDefault("locked", string.Empty)),
                new DatabaseTableColumn("Id", row => row.Id, IsMono: true),
            ],
            filters,
            [new DatabaseStat("Crafts", rows.Count.ToString("N0", CultureInfo.CurrentCulture)), new DatabaseStat("Locale", LocaleName)],
            rows
        );
    }

    private DatabaseRow BuildHideoutCraftRow(HideoutProduction recipe, Dictionary<string, string> locale)
    {
        var id = recipe.Id.ToString();
        var productId = recipe.EndProduct.ToString();
        var title = GetName(productId);
        var area = GetAreaName(recipe.AreaType, locale);
        var time = recipe.ProductionTime > 0 ? FormatDuration(recipe.ProductionTime.Value) : "Instant";
        var locked = recipe.Locked == true ? "Needs unlock" : "Unlocked";
        var propertySource = new DatabaseRowProperties(() => jsonUtil.Serialize(recipe, indented: true) ?? "{}");

        var requirements = (recipe.Requirements ?? []).Select(requirement => BuildCraftRequirementValue(requirement, locale)).ToList();

        var sections = new List<DatabaseDetailSection>
        {
            new(
                "Craft",
                [
                    new DatabaseDetailValue("Product", title, Link: Resolve(productId)),
                    new DatabaseDetailValue("Count", FormatNumber(recipe.Count)),
                    new DatabaseDetailValue("Area", area, Link: Resolve(GetAreaIdsByType().GetValueOrDefault((int?)recipe.AreaType ?? -1))),
                    new DatabaseDetailValue("Time", time),
                    new DatabaseDetailValue("Unlock", locked),
                    new DatabaseDetailValue("Continuous", GetBoolLabel(recipe.Continuous)),
                    new DatabaseDetailValue("Fuel for whole craft", GetBoolLabel(recipe.NeedFuelForAllProductionTime)),
                    new DatabaseDetailValue("Limit", GetNumberLabel(recipe.ProductionLimitCount)),
                ]
            ),
            new("Requirements", requirements, IsList: true),
        };

        return new DatabaseRow(
            id,
            title,
            area,
            $"{FormatNumber(recipe.Count)} × {title} from the {area}.",
            new Dictionary<string, string>
            {
                ["area"] = area,
                ["count"] = FormatNumber(recipe.Count),
                ["locked"] = locked,
                ["time"] = time,
            },
            sections,
            [new DatabaseChip(area, Color.Info), new DatabaseChip(locked, recipe.Locked == true ? Color.Warning : Color.Success)],
            propertySource,
            string.Join(" ", id, title, area, productId, string.Join(" ", requirements.Select(requirement => requirement.Value)))
        );
    }

    private DatabaseDetailValue BuildCraftRequirementValue(Requirement requirement, Dictionary<string, string> locale)
    {
        var templateId = requirement.TemplateId?.ToString();

        return requirement.Type switch
        {
            "Item" or "Tool" => new DatabaseDetailValue(
                requirement.Type,
                $"{FormatNumber(requirement.Count)} × {GetName(templateId)}",
                Link: Resolve(templateId)
            ),
            "Resource" => new DatabaseDetailValue(
                "Resource",
                $"{FormatNumber(requirement.Resource)} of {GetName(templateId)}",
                Link: Resolve(templateId)
            ),
            "Area" => new DatabaseDetailValue(
                "Area",
                $"{GetAreaName((HideoutAreas?)requirement.AreaType, locale)} level {requirement.RequiredLevel}",
                Link: Resolve(GetAreaIdsByType().GetValueOrDefault(requirement.AreaType ?? -1))
            ),
            "QuestComplete" => new DatabaseDetailValue(
                "Quest",
                $"Complete {GetName(requirement.QuestId?.ToString())}",
                Link: Resolve(requirement.QuestId?.ToString())
            ),
            _ => new DatabaseDetailValue(GetNonEmptyValue(requirement.Type, "Requirement"), GetName(templateId), Link: Resolve(templateId)),
        };
    }
}
