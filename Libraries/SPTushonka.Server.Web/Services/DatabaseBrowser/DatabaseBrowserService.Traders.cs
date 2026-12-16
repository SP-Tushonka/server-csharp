using System.Globalization;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Web.Models.Database;
using SPTarkov.Server.Web.Utils;
using Color = MudBlazor.Color;

namespace SPTarkov.Server.Web.Services.DatabaseBrowser;

public partial class DatabaseBrowserService
{
    private DatabaseTableDefinition BuildTradersTable()
    {
        var locale = GetLocale();
        var rows = tradersTable.Values.Select(trader => BuildTraderRow(trader, locale)).OrderBy(row => row.Title).ToList();

        var filters = new List<DatabaseTableFilter>
        {
            new(
                "currency",
                "Currency",
                "All currencies",
                BuildFilterOptions(
                    rows,
                    row => row.Values.GetValueOrDefault("currency", string.Empty),
                    row => row.Values.GetValueOrDefault("currency", string.Empty)
                ),
                row => row.Values.GetValueOrDefault("currency", string.Empty)
            ),
            new(
                "insurance",
                "Insurance",
                "All insurance states",
                BuildFilterOptions(
                    rows,
                    row => row.Values.GetValueOrDefault("insurance", string.Empty),
                    row => row.Values.GetValueOrDefault("insurance", string.Empty)
                ),
                row => row.Values.GetValueOrDefault("insurance", string.Empty)
            ),
            new(
                "repair",
                "Repair",
                "All repair states",
                BuildFilterOptions(
                    rows,
                    row => row.Values.GetValueOrDefault("repair", string.Empty),
                    row => row.Values.GetValueOrDefault("repair", string.Empty)
                ),
                row => row.Values.GetValueOrDefault("repair", string.Empty)
            ),
        };

        return new DatabaseTableDefinition(
            TradersTableId,
            "Traders",
            "Trader templates, assort inventories, services, loyalty levels, and full source properties.",
            "matching traders",
            [
                new DatabaseTableColumn("Name", row => row.Title, IsPrimary: true),
                new DatabaseTableColumn("Currency", row => row.Values.GetValueOrDefault("currency", string.Empty)),
                new DatabaseTableColumn("Assort", row => row.Values.GetValueOrDefault("assortItems", string.Empty)) { IsNumber = true },
                new DatabaseTableColumn("Loyalty", row => row.Values.GetValueOrDefault("loyaltyLevels", string.Empty)) { IsNumber = true },
                new DatabaseTableColumn("Insurance", row => row.Values.GetValueOrDefault("insurance", string.Empty)),
                new DatabaseTableColumn("Repair", row => row.Values.GetValueOrDefault("repair", string.Empty)),
                new DatabaseTableColumn("Id", row => row.Id, IsMono: true),
            ],
            filters,
            [
                new DatabaseStat("Traders", rows.Count.ToString("N0", CultureInfo.CurrentCulture)),
                new DatabaseStat(
                    "Assort items",
                    tradersTable.Values.Sum(trader => trader.Assort?.Items?.Count ?? 0).ToString("N0", CultureInfo.CurrentCulture)
                ),
                new DatabaseStat("Locale", LocaleName),
            ],
            rows
        );
    }

    private DatabaseRow BuildTraderRow(Trader trader, Dictionary<string, string> locale)
    {
        var id = trader.Base.Id.ToString();
        var title = GetTraderName(trader, locale);
        var fullName = GetLocaleValue(
            locale,
            $"{id} FullName",
            string.Join(" ", new[] { trader.Base.Name, trader.Base.Surname }.Where(part => !string.IsNullOrWhiteSpace(part)))
        );
        var description = GetLocaleValue(locale, $"{id} Description", GetNonEmptyValue(fullName, "No trader description available."));
        var location = GetLocaleValue(locale, $"{id} Location", GetNonEmptyValue(trader.Base.Location, "n/a"));
        var currency = trader.Base.Currency?.ToString() ?? "n/a";
        var insurance = GetAvailabilityLabel(trader.Base.Insurance?.Availability);
        var repair = GetAvailabilityLabel(trader.Base.Repair?.Availability);
        var loyaltyLevelCount = trader.Base.LoyaltyLevels?.Count ?? 0;
        var assortItemCount = trader.Assort?.Items?.Count ?? 0;
        var barterSchemeCount = trader.Assort?.BarterScheme?.Count ?? 0;
        var suitCount = trader.Suits?.Count ?? 0;
        var serviceCount = trader.Services?.Count ?? 0;
        var questAssortCount = trader.QuestAssort?.Values.Sum(assort => assort?.Count ?? 0) ?? 0;
        var propertySource = new DatabaseRowProperties(() => jsonUtil.Serialize(trader, indented: true) ?? "{}");

        var values = new Dictionary<string, string>
        {
            ["assortItems"] = assortItemCount.ToString("N0", CultureInfo.CurrentCulture),
            ["currency"] = currency,
            ["insurance"] = insurance,
            ["location"] = location,
            ["loyaltyLevels"] = loyaltyLevelCount.ToString("N0", CultureInfo.CurrentCulture),
            ["repair"] = repair,
        };

        var sections = new List<DatabaseDetailSection>
        {
            new(
                "Identity",
                [
                    new DatabaseDetailValue("Full name", GetNonEmptyValue(fullName, "n/a")),
                    new DatabaseDetailValue("Location", location),
                    new DatabaseDetailValue("Unlocked by default", GetBoolLabel(trader.Base.UnlockedByDefault)),
                ]
            ),
            new(
                "Economy",
                [
                    new DatabaseDetailValue("Currency", currency),
                    new DatabaseDetailValue("Balance RUB", GetMoneyLabel(trader.Base.BalanceRub)),
                    new DatabaseDetailValue("Balance USD", GetMoneyLabel(trader.Base.BalanceDollar)),
                    new DatabaseDetailValue("Balance EUR", GetMoneyLabel(trader.Base.BalanceEuro)),
                    new DatabaseDetailValue("Discount", GetDecimalLabel(trader.Base.Discount)),
                    new DatabaseDetailValue("Buyer up", GetBoolLabel(trader.Base.BuyerUp)),
                ]
            ),
            new(
                "Assort",
                [
                    new DatabaseDetailValue("Items", assortItemCount.ToString("N0", CultureInfo.CurrentCulture)),
                    new DatabaseDetailValue("Barter schemes", barterSchemeCount.ToString("N0", CultureInfo.CurrentCulture)),
                    new DatabaseDetailValue("Next resupply", GetNumberLabel(trader.Assort?.NextResupply)),
                    new DatabaseDetailValue("Quest assort locks", questAssortCount.ToString("N0", CultureInfo.CurrentCulture)),
                    new DatabaseDetailValue(
                        "Sell categories",
                        (trader.Base.SellCategory?.Count ?? 0).ToString("N0", CultureInfo.CurrentCulture)
                    ),
                ]
            ),
            new(
                "Services",
                [
                    new DatabaseDetailValue("Insurance", insurance),
                    new DatabaseDetailValue("Repair", repair),
                    new DatabaseDetailValue("Medic", GetBoolLabel(trader.Base.Medic)),
                    new DatabaseDetailValue("Services", serviceCount.ToString("N0", CultureInfo.CurrentCulture)),
                    new DatabaseDetailValue("Suits", suitCount.ToString("N0", CultureInfo.CurrentCulture)),
                ]
            ),
            new("Loyalty levels", BuildTraderLoyaltyValues(trader.Base.LoyaltyLevels), IsList: true),
        };

        var chips = new List<DatabaseChip> { new(currency, Color.Warning) };

        if (trader.Base.Insurance?.Availability == true)
        {
            chips.Add(new DatabaseChip("Insurance", Color.Success));
        }

        if (trader.Base.Repair?.Availability == true)
        {
            chips.Add(new DatabaseChip("Repair", Color.Success));
        }

        return new DatabaseRow(
            id,
            title,
            fullName,
            description,
            values,
            sections,
            chips,
            propertySource,
            string.Join(" ", id, title, fullName, location, currency, insurance, repair)
        )
        {
            ImageUrl = trader.Base.Avatar,
            Assort = new Lazy<DatabaseTraderAssort>(() => BuildTraderAssort(trader, title, locale)),
        };
    }

    private DatabaseTraderAssort BuildTraderAssort(Trader trader, string traderName, Dictionary<string, string> locale)
    {
        var assortItems = trader.Assort?.Items ?? [];
        var rows = new List<DatabaseTraderAssortRow>(assortItems.Count);
        var loyaltyLevels = new HashSet<int>();
        var rootItemCount = 0;
        var barterCount = 0;

        foreach (var item in assortItems)
        {
            var loyaltyLevel = trader.Assort?.LoyalLevelItems?.GetValueOrDefault(item.Id);
            if (loyaltyLevel is not null)
            {
                loyaltyLevels.Add(loyaltyLevel.Value);
            }

            var barterSchemes = trader.Assort?.BarterScheme?.GetValueOrDefault(item.Id) ?? [];
            if (barterSchemes.Count > 0)
            {
                barterCount++;
            }

            if (item.ParentId == "hideout")
            {
                rootItemCount++;
            }

            rows.Add(BuildTraderAssortRow(item, locale, loyaltyLevel, barterSchemes));
        }

        return new DatabaseTraderAssort(
            trader.Base.Id.ToString(),
            traderName,
            [
                new DatabaseStat("All items", rows.Count.ToString("N0", CultureInfo.CurrentCulture)),
                new DatabaseStat("Items for sale", rootItemCount.ToString("N0", CultureInfo.CurrentCulture)),
                new DatabaseStat("Barters", barterCount.ToString("N0", CultureInfo.CurrentCulture)),
            ],
            loyaltyLevels.Order().Select(level => level.ToString(CultureInfo.InvariantCulture)).ToList(),
            rows
        );
    }

    private DatabaseTraderAssortRow BuildTraderAssortRow(
        Item item,
        Dictionary<string, string> locale,
        int? loyaltyLevel,
        IReadOnlyList<List<BarterScheme>> barterSchemes
    )
    {
        var itemId = item.Id.ToString();
        var templateId = item.Template.ToString();
        var name = GetName(templateId);
        var shortName = GetLocaleValue(locale, $"{templateId} ShortName", string.Empty);
        var parentId = item.ParentId ?? string.Empty;
        var slotId = GetNonEmptyValue(item.SlotId, "n/a");
        var loyaltyLabel = loyaltyLevel is null ? "n/a" : $"LL{loyaltyLevel.Value}";
        var barter =
            barterSchemes.Count == 0
                ? "n/a"
                : $"{barterSchemes.Count.ToString("N0", CultureInfo.CurrentCulture)} option{(barterSchemes.Count == 1 ? string.Empty : "s")}";

        return new DatabaseTraderAssortRow(
            itemId,
            templateId,
            name,
            shortName,
            parentId,
            slotId,
            loyaltyLabel,
            loyaltyLevel?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            barter,
            string.Join(" ", itemId, templateId, name, shortName, parentId, slotId, loyaltyLabel),
            () => BuildTraderAssortRowDetails(item, itemId, templateId, parentId, slotId, loyaltyLevel, loyaltyLabel, barter, barterSchemes)
        );
    }

    private DatabaseTraderAssortRowDetails BuildTraderAssortRowDetails(
        Item item,
        string itemId,
        string templateId,
        string parentId,
        string slotId,
        int? loyaltyLevel,
        string loyaltyLabel,
        string barter,
        IReadOnlyList<List<BarterScheme>> barterSchemes
    )
    {
        var propertiesJson =
            jsonUtil.Serialize(
                new
                {
                    Item = item,
                    BarterScheme = barterSchemes,
                    LoyaltyLevel = loyaltyLevel,
                },
                indented: true
            ) ?? "{}";
        var properties = JsonPropertyFlattener.BuildProperties(propertiesJson);

        var sections = new List<DatabaseDetailSection>
        {
            new(
                "Item",
                [
                    new DatabaseDetailValue("Template", GetName(templateId), Link: Resolve(templateId)),
                    new DatabaseDetailValue("Item id", itemId, IsMono: true),
                    new DatabaseDetailValue("Parent", GetNonEmptyValue(parentId, "root"), IsMono: !string.IsNullOrWhiteSpace(parentId)),
                    new DatabaseDetailValue("Slot", slotId),
                    new DatabaseDetailValue("Loyalty", loyaltyLabel),
                    new DatabaseDetailValue("Barter", barter),
                    new DatabaseDetailValue("Stack", GetNumberLabel(item.Upd?.StackObjectsCount)),
                ]
            ),
        };

        for (var index = 0; index < barterSchemes.Count; index++)
        {
            var requirements = barterSchemes[index]
                .Select(requirement => new DatabaseDetailValue(
                    "Cost",
                    $"{FormatNumber(requirement.Count)} × {GetName(requirement.Template.ToString())}",
                    Link: Resolve(requirement.Template.ToString())
                ))
                .ToList();

            sections.Add(
                new DatabaseDetailSection(barterSchemes.Count == 1 ? "Price" : $"Price option {index + 1}", requirements, IsList: true)
            );
        }

        return new DatabaseTraderAssortRowDetails(sections, properties, propertiesJson);
    }

    private static List<DatabaseDetailValue> BuildTraderLoyaltyValues(IReadOnlyList<TraderLoyaltyLevel>? loyaltyLevels)
    {
        var values = new List<DatabaseDetailValue>();

        for (var index = 0; index < (loyaltyLevels?.Count ?? 0); index++)
        {
            var level = loyaltyLevels![index];
            values.Add(
                new DatabaseDetailValue(
                    $"LL{index + 1}",
                    $"Level {GetNumberLabel(level.MinLevel)}, standing {GetDecimalLabel(level.MinStanding)}, sales {GetLongLabel(level.MinSalesSum)}"
                )
            );
        }

        return values;
    }

    private static string GetAvailabilityLabel(bool? availability)
    {
        return availability switch
        {
            true => "Available",
            false => "Unavailable",
            _ => "n/a",
        };
    }

    private static string GetMoneyLabel(decimal? value)
    {
        return value is null ? "n/a" : value.Value.ToString("N0", CultureInfo.CurrentCulture);
    }

    private static string GetDecimalLabel(decimal? value)
    {
        return value is null ? "n/a" : value.Value.ToString("N2", CultureInfo.CurrentCulture);
    }

    private static string GetDecimalLabel(double? value)
    {
        return value is null ? "n/a" : value.Value.ToString("N2", CultureInfo.CurrentCulture);
    }

    private static string GetLongLabel(long? value)
    {
        return value is null ? "n/a" : value.Value.ToString("N0", CultureInfo.CurrentCulture);
    }
}
