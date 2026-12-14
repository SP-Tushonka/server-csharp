using System.Collections.Concurrent;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Web.Models.Database;

namespace SPTarkov.Server.Web.Services.DatabaseBrowser;

/// <summary>
///     Builds the SIC database browser tables on first use and shares them between every open browser until refreshed
/// </summary>
[Injectable(InjectionType.Singleton)]
public partial class DatabaseBrowserService(
    TemplateTable templateTable,
    BotTable botTable,
    GlobalTable globalTable,
    TradersTable tradersTable,
    HideoutTable hideoutTable,
    LocationTable locationTable,
    LocaleTable localeTable,
    LocaleService localeService,
    ServerLocalisationService serverLocalisationService,
    JsonUtil jsonUtil
)
{
    public const string ItemsTableId = "items";
    public const string QuestsTableId = "quests";
    public const string TradersTableId = "traders";
    public const string HideoutAreasTableId = "hideout-areas";
    public const string HideoutCraftsTableId = "hideout-crafts";
    public const string LocationsTableId = "locations";
    public const string AchievementsTableId = "achievements";
    public const string CustomAchievementsTableId = "custom-achievements";
    public const string PrestigeTableId = "prestige";
    public const string EditionsTableId = "editions";
    public const string HandbookTableId = "handbook";
    public const string CustomizationTableId = "customization";
    public const string GlobalsTableId = "globals";
    public const string BotsTableId = "bots";
    public const string LocalesTableId = "locales";

    private CacheState _state = new();

    public IReadOnlyList<DatabaseTableInfo> Tables { get; } =
    [
        new(ItemsTableId, "Items"),
        new(QuestsTableId, "Quests"),
        new(TradersTableId, "Traders"),
        new(HideoutAreasTableId, "Hideout areas"),
        new(HideoutCraftsTableId, "Hideout crafts"),
        new(LocationsTableId, "Locations"),
        new(AchievementsTableId, "Achievements"),
        new(CustomAchievementsTableId, "Custom achievements"),
        new(PrestigeTableId, "Prestige"),
        new(EditionsTableId, "Editions"),
        new(HandbookTableId, "Handbook"),
        new(CustomizationTableId, "Customization"),
        new(GlobalsTableId, "Globals"),
        new(BotsTableId, "Bots"),
        new(LocalesTableId, "Locale"),
    ];

    public DateTime CachedSince
    {
        get { return _state.CreatedAt; }
    }

    /// <summary>
    ///     Locale the tables are built in, which is English when the configured one is missing
    /// </summary>
    public string LocaleName
    {
        get
        {
            var desired = localeService.GetDesiredGameLocale();
            return localeTable.Global.ContainsKey(desired) ? desired : "en";
        }
    }

    public DatabaseTableDefinition GetTable(string tableId)
    {
        var state = _state;
        var table = state.Tables.GetOrAdd(tableId, id => new Lazy<DatabaseTableDefinition>(() => BuildTable(id)));

        try
        {
            return table.Value;
        }
        catch
        {
            // Lazy keeps the exception, so a failed build would otherwise stay failed until a refresh
            state.Tables.TryRemove(tableId, out _);
            throw;
        }
    }

    /// <summary>
    ///     Drop every cached table, link and relation so the next request rebuilds them
    /// </summary>
    public void Refresh()
    {
        _state = new CacheState();
    }

    private DatabaseTableDefinition BuildTable(string tableId)
    {
        var name = Tables.FirstOrDefault(table => table.Id == tableId)?.Name ?? tableId;

        try
        {
            return tableId switch
            {
                ItemsTableId => BuildItemsTable(),
                QuestsTableId => BuildQuestsTable(),
                TradersTableId => BuildTradersTable(),
                HideoutAreasTableId => BuildHideoutAreasTable(),
                HideoutCraftsTableId => BuildHideoutCraftsTable(),
                LocationsTableId => BuildLocationsTable(),
                AchievementsTableId => BuildAchievementsTable(),
                CustomAchievementsTableId => BuildCustomAchievementsTable(),
                PrestigeTableId => BuildPrestigeTable(),
                EditionsTableId => BuildEditionsTable(),
                HandbookTableId => BuildHandbookTable(),
                CustomizationTableId => BuildCustomizationTable(),
                GlobalsTableId => BuildGlobalsTable(),
                BotsTableId => BuildBotsTable(),
                LocalesTableId => BuildLocalesTable(),
                _ => throw new ArgumentOutOfRangeException(nameof(tableId), tableId, "Unknown database table."),
            };
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException($"Failed to build {name} database table.", exception);
        }
    }

    private Dictionary<string, string> GetLocale()
    {
        return localeService.GetLocaleDb(LocaleName);
    }

    private sealed class CacheState
    {
        public ConcurrentDictionary<string, Lazy<DatabaseTableDefinition>> Tables { get; } = [];

        public ConcurrentDictionary<string, Lazy<object>> Lookups { get; } = [];

        public DateTime CreatedAt { get; } = DateTime.Now;
    }
}
