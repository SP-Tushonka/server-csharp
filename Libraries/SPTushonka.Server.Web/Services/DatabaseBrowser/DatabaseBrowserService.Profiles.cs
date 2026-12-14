using System.Globalization;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Web.Models.Database;
using Color = MudBlazor.Color;

namespace SPTarkov.Server.Web.Services.DatabaseBrowser;

public partial class DatabaseBrowserService
{
    private DatabaseTableDefinition BuildPrestigeTable()
    {
        var locale = GetLocale();
        var rows = templateTable.Prestige.Elements.Select((prestige, index) => BuildPrestigeRow(prestige, index + 1, locale)).ToList();

        return new DatabaseTableDefinition(
            PrestigeTableId,
            "Prestige",
            "Prestige levels, what each one asks for and what it awards.",
            "prestige levels",
            [
                new DatabaseTableColumn("Name", row => row.Title, IsPrimary: true),
                new DatabaseTableColumn("Requirements", row => row.Values.GetValueOrDefault("conditions", string.Empty))
                {
                    IsNumber = true,
                },
                new DatabaseTableColumn("Rewards", row => row.Values.GetValueOrDefault("rewards", string.Empty)) { IsNumber = true },
                new DatabaseTableColumn("Skill transfer", row => row.Values.GetValueOrDefault("skillTransfer", string.Empty)),
                new DatabaseTableColumn("Id", row => row.Id, IsMono: true),
            ],
            [],
            [new DatabaseStat("Levels", rows.Count.ToString("N0", CultureInfo.CurrentCulture)), new DatabaseStat("Locale", LocaleName)],
            rows
        );
    }

    private DatabaseRow BuildPrestigeRow(PrestigeElement prestige, int level, Dictionary<string, string> locale)
    {
        var title = $"Prestige {level}";
        var transfer = prestige.TransferConfigs;
        var skillTransfer = transfer?.SkillConfig is null ? "n/a" : $"{transfer.SkillConfig.TransferMultiplier:P0}";
        var masteringTransfer = transfer?.MasteringConfig is null ? "n/a" : $"{transfer.MasteringConfig.TransferMultiplier:P0}";
        var stash = transfer?.StashConfig;
        var propertySource = new DatabaseRowProperties(() => jsonUtil.Serialize(prestige, indented: true) ?? "{}");

        var sections = new List<DatabaseDetailSection>
        {
            new(
                "Transfer",
                [
                    new DatabaseDetailValue("Skill transfer", skillTransfer),
                    new DatabaseDetailValue("Mastering transfer", masteringTransfer),
                    new DatabaseDetailValue("Transfer stash", stash is null ? "n/a" : $"{stash.XCellCount} x {stash.YCellCount}"),
                ]
            ),
            new("Requirements", BuildConditionValues(prestige.Conditions, locale), IsList: true),
            new("Rewards", BuildRewardValues(prestige.Rewards), IsList: true),
        };

        return new DatabaseRow(
            prestige.Id,
            title,
            "Prestige",
            $"Requirements and rewards for prestige level {level}.",
            new Dictionary<string, string>
            {
                ["conditions"] = (prestige.Conditions?.Count ?? 0).ToString("N0", CultureInfo.CurrentCulture),
                ["rewards"] = (prestige.Rewards?.Count ?? 0).ToString("N0", CultureInfo.CurrentCulture),
                ["skillTransfer"] = skillTransfer,
            },
            sections,
            [new DatabaseChip(title, Color.Warning)],
            propertySource,
            string.Join(" ", prestige.Id, title)
        )
        {
            ImageUrl = prestige.Image,
        };
    }

    private DatabaseTableDefinition BuildEditionsTable()
    {
        var rows = templateTable.Profiles.Select(pair => BuildEditionRow(pair.Key, pair.Value)).ToList();

        return new DatabaseTableDefinition(
            EditionsTableId,
            "Editions",
            "Profile templates offered when creating an account, with their starting traders and inventory.",
            "matching editions",
            [
                new DatabaseTableColumn("Name", row => row.Title, IsPrimary: true),
                new DatabaseTableColumn("Items", row => row.Values.GetValueOrDefault("items", string.Empty)) { IsNumber = true },
                new DatabaseTableColumn("Suits", row => row.Values.GetValueOrDefault("suits", string.Empty)) { IsNumber = true },
                new DatabaseTableColumn("Flea blocked", row => row.Values.GetValueOrDefault("fleaBlocked", string.Empty)),
            ],
            [],
            [new DatabaseStat("Editions", rows.Count.ToString("N0", CultureInfo.CurrentCulture))],
            rows
        );
    }

    private DatabaseRow BuildEditionRow(string name, ProfileSides edition)
    {
        var description = string.IsNullOrWhiteSpace(edition.DescriptionLocaleKey)
            ? "No description available."
            : serverLocalisationService.GetText(edition.DescriptionLocaleKey);
        var side = edition.Usec ?? edition.Bear;
        var trader = side?.Trader;
        var itemCount = side?.Character?.Inventory?.Items?.Count ?? 0;
        var suitCount = side?.Suits?.Count ?? 0;
        var fleaBlocked = trader?.FleaBlockedDays is null ? "n/a" : $"{trader.FleaBlockedDays} days";
        var propertySource = new DatabaseRowProperties(() => jsonUtil.Serialize(edition, indented: true) ?? "{}");

        var standings = (trader?.InitialStanding ?? [])
            .Select(pair =>
            {
                // Standings have a "default" entry for every trader that is not listed
                var isTraderId = MongoId.IsValidMongoId(pair.Key);
                var traderName = isTraderId ? GetName(pair.Key) : "Other traders";
                var loyalty = isTraderId ? trader?.InitialLoyaltyLevel?.GetValueOrDefault(new MongoId(pair.Key)) : null;
                return new DatabaseDetailValue(
                    loyalty is null ? "Standing" : $"LL{loyalty}",
                    $"{traderName} {FormatNumber(pair.Value)}",
                    Link: Resolve(pair.Key)
                );
            })
            .ToList();

        var sections = new List<DatabaseDetailSection>
        {
            new(
                "Start",
                [
                    new DatabaseDetailValue("Inventory items", itemCount.ToString("N0", CultureInfo.CurrentCulture)),
                    new DatabaseDetailValue("Suits", suitCount.ToString("N0", CultureInfo.CurrentCulture)),
                    new DatabaseDetailValue("Level", GetNumberLabel(side?.Character?.Info?.Level)),
                    new DatabaseDetailValue("Sales sum", GetNumberLabel(trader?.InitialSalesSum)),
                    new DatabaseDetailValue("Jaeger unlocked", GetBoolLabel(trader?.JaegerUnlocked)),
                    new DatabaseDetailValue("Flea blocked", fleaBlocked),
                ]
            ),
            new("Traders", standings, IsList: true),
        };

        return new DatabaseRow(
            name,
            name,
            "Edition",
            description,
            new Dictionary<string, string>
            {
                ["fleaBlocked"] = fleaBlocked,
                ["items"] = itemCount.ToString("N0", CultureInfo.CurrentCulture),
                ["suits"] = suitCount.ToString("N0", CultureInfo.CurrentCulture),
            },
            sections,
            [new DatabaseChip("Edition", Color.Warning)],
            propertySource,
            string.Join(" ", name, description)
        );
    }
}
