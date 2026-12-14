using System.Globalization;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Web.Models.Database;
using Color = MudBlazor.Color;

namespace SPTarkov.Server.Web.Services.DatabaseBrowser;

public partial class DatabaseBrowserService
{
    private DatabaseTableDefinition BuildLocationsTable()
    {
        var locale = GetLocale();
        var rows = GetLocations().Select(location => BuildLocationRow(location, locale)).OrderBy(row => row.Title).ToList();

        var filters = new List<DatabaseTableFilter>
        {
            new(
                "enabled",
                "Availability",
                "All locations",
                BuildFilterOptions(
                    rows,
                    row => row.Values.GetValueOrDefault("availability", string.Empty),
                    row => row.Values.GetValueOrDefault("availability", string.Empty)
                ),
                row => row.Values.GetValueOrDefault("availability", string.Empty)
            ),
        };

        return new DatabaseTableDefinition(
            LocationsTableId,
            "Locations",
            "Raid locations with their timers, bosses, exits and spawn settings.",
            "matching locations",
            [
                new DatabaseTableColumn("Name", row => row.Title, IsPrimary: true),
                new DatabaseTableColumn("Key", row => row.Values.GetValueOrDefault("key", string.Empty), IsMono: true),
                new DatabaseTableColumn("Raid time", row => row.Values.GetValueOrDefault("raidTime", string.Empty)),
                new DatabaseTableColumn("Bosses", row => row.Values.GetValueOrDefault("bosses", string.Empty)) { IsNumber = true },
                new DatabaseTableColumn("Exits", row => row.Values.GetValueOrDefault("exits", string.Empty)) { IsNumber = true },
                new DatabaseTableColumn("Availability", row => row.Values.GetValueOrDefault("availability", string.Empty)),
                new DatabaseTableColumn("Id", row => row.Id, IsMono: true),
            ],
            filters,
            [new DatabaseStat("Locations", rows.Count.ToString("N0", CultureInfo.CurrentCulture)), new DatabaseStat("Locale", LocaleName)],
            rows
        );
    }

    private DatabaseRow BuildLocationRow(LocationBase location, Dictionary<string, string> locale)
    {
        var id = location.IdField.ToString();
        var title = GetLocationName(location, locale);
        var description = GetLocaleValue(locale, $"{id} Description", "No description available.");
        var raidTime = location.EscapeTimeLimit is null ? "n/a" : $"{location.EscapeTimeLimit:0} min";
        var raidTimePve = location.EscapeTimeLimitPVE is null ? "n/a" : $"{location.EscapeTimeLimitPVE:0} min";
        var availability =
            !location.Enabled ? "Disabled"
            : location.Locked == true ? "Locked"
            : "Enabled";
        var bosses = (location.BossLocationSpawn ?? []).Where(boss => !string.IsNullOrWhiteSpace(boss.BossName)).ToList();
        var exits = (location.Exits ?? []).ToList();
        var propertySource = new DatabaseRowProperties(() => jsonUtil.Serialize(location, indented: true) ?? "{}");

        var sections = new List<DatabaseDetailSection>
        {
            new(
                "Raid",
                [
                    new DatabaseDetailValue("Key", location.Id, IsMono: true),
                    new DatabaseDetailValue("Raid time", raidTime),
                    new DatabaseDetailValue("Raid time PvE", raidTimePve),
                    new DatabaseDetailValue("Players", $"{location.MinPlayers}-{location.MaxPlayers}"),
                    new DatabaseDetailValue("Max bots", location.BotMax.ToString("N0", CultureInfo.CurrentCulture)),
                    new DatabaseDetailValue(
                        "Spawn points",
                        (location.SpawnPointParams?.Count() ?? 0).ToString("N0", CultureInfo.CurrentCulture)
                    ),
                    new DatabaseDetailValue("Waves", (location.Waves?.Count ?? 0).ToString("N0", CultureInfo.CurrentCulture)),
                    new DatabaseDetailValue("Insurance", GetBoolLabel(location.Insurance)),
                    new DatabaseDetailValue("Availability", availability),
                ]
            ),
            new(
                "Bosses",
                bosses
                    .Select(boss => new DatabaseDetailValue(
                        $"{boss.BossChance:0}%",
                        $"{boss.BossName} in {GetNonEmptyValue(boss.BossZone, "any zone").Replace(",", ", ", StringComparison.Ordinal)}"
                    ))
                    .ToList(),
                IsList: true
            ),
            new(
                "Exits",
                exits
                    .OrderBy(exit => exit.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(exit => new DatabaseDetailValue(
                        $"{exit.Chance:0}%",
                        $"{GetLocaleValue(locale, exit.Name ?? string.Empty, exit.Name ?? "Unnamed")}, {exit.ExfiltrationTime:0} s, {exit.PassageRequirement}"
                    ))
                    .ToList(),
                IsList: true
            ),
        };

        return new DatabaseRow(
            id,
            title,
            location.Id,
            description,
            new Dictionary<string, string>
            {
                ["availability"] = availability,
                ["bosses"] = bosses.Count.ToString("N0", CultureInfo.CurrentCulture),
                ["exits"] = exits.Count.ToString("N0", CultureInfo.CurrentCulture),
                ["key"] = location.Id,
                ["raidTime"] = raidTime,
            },
            sections,
            [new DatabaseChip(availability, location.Enabled ? Color.Success : Color.Secondary)],
            propertySource,
            string.Join(" ", id, title, location.Id, string.Join(" ", bosses.Select(boss => boss.BossName)))
        );
    }
}
