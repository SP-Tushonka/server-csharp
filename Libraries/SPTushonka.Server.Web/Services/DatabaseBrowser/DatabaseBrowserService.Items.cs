using System.Globalization;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Web.Models.Database;
using Color = MudBlazor.Color;

namespace SPTarkov.Server.Web.Services.DatabaseBrowser;

public partial class DatabaseBrowserService
{
    private DatabaseTableDefinition BuildItemsTable()
    {
        var locale = GetLocale();
        var handbook = templateTable.Handbook;
        var handbookItems = (handbook.Items ?? []).ToDictionary(item => item.Id.ToString(), item => item);
        var categoryNames = BuildCategoryNames(handbook.Categories ?? [], locale);
        var categoryParents = (handbook.Categories ?? []).ToDictionary(
            category => category.Id.ToString(),
            category => category.ParentId?.ToString()
        );

        var rows = templateTable
            .Items.Values.Select(item => BuildItemRow(item, locale, handbookItems, categoryNames, categoryParents))
            .OrderBy(row => row.Title)
            .ToList();

        var categoryOptions = categoryNames
            .Keys.Select(categoryId => new DatabaseFilterOption(
                categoryId,
                string.Join(
                    " › ",
                    GetCategoryPath(categoryId, categoryParents).AsEnumerable().Reverse().Select(id => GetCategoryName(id, categoryNames))
                )
            ))
            .OrderBy(option => option.Label)
            .ToList();

        var filters = new List<DatabaseTableFilter>
        {
            new(
                "category",
                "Handbook category",
                "All categories",
                categoryOptions,
                row => row.Values.GetValueOrDefault("categoryId", string.Empty),
                (row, categoryId) => row.Values.GetValueOrDefault("categoryPath", string.Empty).Split('|').Contains(categoryId)
            ),
            new(
                "type",
                "Type",
                "All types",
                BuildFilterOptions(
                    rows,
                    row => row.Values.GetValueOrDefault("type", string.Empty),
                    row => row.Values.GetValueOrDefault("type", string.Empty)
                ),
                row => row.Values.GetValueOrDefault("type", string.Empty)
            ),
        };

        return new DatabaseTableDefinition(
            ItemsTableId,
            "Items",
            "Item templates, prices, categories, and core item properties.",
            "matching item templates",
            [
                new DatabaseTableColumn("Name", row => row.Title, IsPrimary: true),
                new DatabaseTableColumn("Type", row => row.Values.GetValueOrDefault("type", string.Empty)),
                new DatabaseTableColumn("Category", row => row.Values.GetValueOrDefault("category", string.Empty)),
                new DatabaseTableColumn("Size", row => row.Values.GetValueOrDefault("size", string.Empty)),
                new DatabaseTableColumn("Handbook ₽", row => row.Values.GetValueOrDefault("price", string.Empty)) { IsNumber = true },
                new DatabaseTableColumn("Flea ₽", row => row.Values.GetValueOrDefault("fleaPrice", string.Empty)) { IsNumber = true },
                new DatabaseTableColumn("Id", row => row.Id, IsMono: true),
            ],
            filters,
            [
                new DatabaseStat("Items", rows.Count.ToString("N0", CultureInfo.CurrentCulture)),
                new DatabaseStat("Categories", (handbook.Categories?.Count ?? 0).ToString("N0", CultureInfo.CurrentCulture)),
                new DatabaseStat("Locale", LocaleName),
            ],
            rows
        );
    }

    private DatabaseRow BuildItemRow(
        TemplateItem item,
        Dictionary<string, string> locale,
        Dictionary<string, HandbookItem> handbookItems,
        Dictionary<string, string> categoryNames,
        Dictionary<string, string?> categoryParents
    )
    {
        var id = item.Id.ToString();
        var handbookItem = handbookItems.GetValueOrDefault(id);
        var categoryId = handbookItem?.ParentId.ToString() ?? string.Empty;
        var categoryPath = string.Join('|', GetCategoryPath(categoryId, categoryParents));
        var categoryName = GetCategoryName(categoryId, categoryNames);
        var type = item.Type ?? "Unknown";
        var title = GetItemTitle(item, locale);
        var shortName = GetLocaleValue(locale, $"{id} ShortName", item.Properties?.ShortName ?? string.Empty);
        var description = GetLocaleValue(locale, $"{id} Description", item.Properties?.Description ?? "No description available.");
        var priceLabel = GetPriceLabel(handbookItem?.Price);
        var fleaPriceLabel = GetPriceLabel(templateTable.Prices.TryGetValue(item.Id, out var fleaPrice) ? fleaPrice : null);
        var sizeLabel = GetSizeLabel(item);
        var parentId = item.Parent.ToString();
        var propertySource = new DatabaseRowProperties(() => jsonUtil.Serialize(item.Properties, indented: true) ?? "{}");

        var values = new Dictionary<string, string>
        {
            ["category"] = categoryName,
            ["categoryId"] = categoryId,
            ["categoryPath"] = categoryPath,
            ["fleaPrice"] = fleaPriceLabel,
            ["internalName"] = item.Name ?? id,
            ["price"] = priceLabel,
            ["shortName"] = shortName,
            ["size"] = sizeLabel,
            ["type"] = type,
        };

        var sections = new List<DatabaseDetailSection>
        {
            new(
                "Template",
                [
                    new DatabaseDetailValue("Parent", GetName(parentId), Link: Resolve(parentId)),
                    new DatabaseDetailValue("Category", categoryName, Link: Resolve(categoryId)),
                    new DatabaseDetailValue("Internal name", item.Name ?? id, IsMono: true),
                    new DatabaseDetailValue("Short name", GetNonEmptyValue(shortName, "n/a")),
                    new DatabaseDetailValue("Handbook price", priceLabel),
                    new DatabaseDetailValue("Flea price", fleaPriceLabel),
                    new DatabaseDetailValue("Dimensions", sizeLabel),
                    new DatabaseDetailValue("Weight", GetWeightLabel(item)),
                    new DatabaseDetailValue("Stack max", GetStackLabel(item)),
                    new DatabaseDetailValue("Ragfair", GetRagfairLabel(item)),
                ]
            ),
        };

        var chips = new List<DatabaseChip> { new(type, Color.Warning), new(categoryName, Color.Info) };

        if (item.Properties?.QuestItem == true)
        {
            chips.Add(new DatabaseChip("Quest item", Color.Success));
        }

        return new DatabaseRow(
            id,
            title,
            shortName,
            description,
            values,
            sections,
            chips,
            propertySource,
            string.Join(" ", id, title, shortName, description, item.Name, type, categoryName)
        );
    }

    private static List<string> GetCategoryPath(string categoryId, Dictionary<string, string?> categoryParents)
    {
        List<string> path = [];
        var current = categoryId;

        while (!string.IsNullOrWhiteSpace(current) && !path.Contains(current))
        {
            path.Add(current);
            current = categoryParents.GetValueOrDefault(current);
        }

        return path;
    }

    private static Dictionary<string, string> BuildCategoryNames(
        IEnumerable<HandbookCategory> categories,
        Dictionary<string, string> locale
    )
    {
        return categories.ToDictionary(
            category => category.Id.ToString(),
            category =>
            {
                var id = category.Id.ToString();
                return GetLocaleValue(locale, id, id);
            }
        );
    }

    private static string GetCategoryName(string categoryId, Dictionary<string, string> categoryNames)
    {
        if (string.IsNullOrWhiteSpace(categoryId))
        {
            return "Uncategorized";
        }

        return categoryNames.GetValueOrDefault(categoryId, categoryId);
    }
}
