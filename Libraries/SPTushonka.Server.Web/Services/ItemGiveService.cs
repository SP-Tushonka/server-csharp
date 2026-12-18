using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Services.Items;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils.Cloners;
using SPTarkov.Server.Web.Models.Profiles;

namespace SPTarkov.Server.Web.Services;

/// <summary>
///     Sends items to a player's mailbox and TarCoins to their balance. A player in game gets both straight away
/// </summary>
[Injectable(InjectionType.Singleton)]
public class ItemGiveService(
    TemplateTable templateTable,
    ItemHelper itemHelper,
    InventoryHelper inventoryHelper,
    PresetHelper presetHelper,
    ItemFilterService itemFilterService,
    LocaleService localeService,
    MailSendService mailSendService,
    TarcoinStoreService tarcoinStoreService,
    SaveServer saveServer,
    ICloner cloner
)
{
    /// <summary>
    ///     Most separate items one mail may hold and still open in the game
    /// </summary>
    public const int MaxItemsPerDelivery = 500;

    private static readonly HashSet<MongoId> _excludedBaseClasses =
    [
        BaseClasses.HIDEOUT_AREA_CONTAINER,
        BaseClasses.LOOT_CONTAINER,
        BaseClasses.BUILT_IN_INSERTS,
        BaseClasses.MOB_CONTAINER,
        BaseClasses.STASH,
        BaseClasses.SORTING_TABLE,
        BaseClasses.INVENTORY,
        BaseClasses.STATIONARY_CONTAINER,
        BaseClasses.POCKETS,
    ];

    // The default presets of these cartridges include the launcher
    private static readonly HashSet<MongoId> _excludedPresetItems =
    [
        ItemTpl.FLARE_RSP30_REACTIVE_SIGNAL_CARTRIDGE_RED,
        ItemTpl.FLARE_RSP30_REACTIVE_SIGNAL_CARTRIDGE_GREEN,
        ItemTpl.FLARE_RSP30_REACTIVE_SIGNAL_CARTRIDGE_YELLOW,
    ];

    private readonly Lock _catalogLock = new();
    private List<GiveItemOption>? _catalog;
    private List<GiveItemCategory>? _categories;

    /// <summary>
    ///     Top level handbook categories that hold at least one giveable item, by name
    /// </summary>
    public IReadOnlyList<GiveItemCategory> Categories
    {
        get
        {
            GetCatalog();
            return _categories!;
        }
    }

    /// <summary>
    ///     Find items by name, short name or template id
    /// </summary>
    /// <param name="query">Text to look for, null to list a whole category</param>
    /// <param name="categoryId">Top level handbook category to search in, null for all of them</param>
    /// <param name="limit">Most results to return</param>
    /// <returns>Matching items with the closest names first</returns>
    public IReadOnlyList<GiveItemOption> Search(string? query, string? categoryId = null, int limit = 50)
    {
        var options = GetCatalog().Where(option => categoryId is null || option.RootCategoryId == categoryId);

        if (string.IsNullOrWhiteSpace(query))
        {
            return categoryId is null ? [] : options.Take(limit).ToList();
        }

        var text = query.Trim();

        return options
            .Where(option =>
                option.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
                || option.ShortName.Contains(text, StringComparison.OrdinalIgnoreCase)
                || option.Tpl.Equals(text, StringComparison.OrdinalIgnoreCase)
            )
            .OrderByDescending(option =>
                option.Name.Equals(text, StringComparison.OrdinalIgnoreCase)
                || option.ShortName.Equals(text, StringComparison.OrdinalIgnoreCase)
            )
            .ThenByDescending(option => option.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase))
            .ThenBy(option => option.Name.Length)
            .Take(limit)
            .ToList();
    }

    public GiveItemOption? GetOption(string tpl)
    {
        return GetCatalog().FirstOrDefault(option => option.Tpl == tpl);
    }

    /// <summary>
    ///     Check whether a line goes to the TarCoin balance instead of the mailbox
    /// </summary>
    /// <param name="line">Item and count</param>
    /// <returns>True for TarCoins</returns>
    public static bool IsTarcoin(GiveItemLine line)
    {
        return line.Tpl == ItemTpl.MONEY_TARCOIN.ToString();
    }

    /// <summary>
    ///     Count how many separate items a line becomes in the mail
    /// </summary>
    /// <param name="line">Item and count</param>
    /// <returns>Number of stacks, or the count for items that do not stack. TarCoins take no room in the mail</returns>
    public int CountMailItems(GiveItemLine line)
    {
        var option = GetOption(line.Tpl);
        if (option is null || line.Count <= 0 || IsTarcoin(line))
        {
            return 0;
        }

        return option.IsPreset || option.StackMaxSize <= 1 ? line.Count : (int)Math.Ceiling(line.Count / (double)option.StackMaxSize);
    }

    /// <summary>
    ///     Mail the items to the player as one system message, add TarCoins to their balance and save the profile
    /// </summary>
    /// <param name="profileId">Player to send to</param>
    /// <param name="lines">Items and counts</param>
    /// <param name="message">Message text shown with the delivery</param>
    /// <param name="foundInRaid">Mark the items found in raid. Money and ammo never are</param>
    /// <returns>How many items were mailed</returns>
    public async Task<int> GiveAsync(MongoId profileId, IReadOnlyList<GiveItemLine> lines, string message, bool foundInRaid)
    {
        if (!saveServer.ProfileExists(profileId))
        {
            throw new InvalidOperationException("The server can't find this profile.");
        }

        if (lines.Count == 0)
        {
            throw new InvalidOperationException("Add at least one item.");
        }

        var mailItemCount = lines.Sum(CountMailItems);
        if (mailItemCount > MaxItemsPerDelivery)
        {
            throw new InvalidOperationException(
                $"You can send up to {MaxItemsPerDelivery} separate items at once, and this is {mailItemCount}."
            );
        }

        List<Item> items = [];
        var tarcoins = 0;

        foreach (var line in lines)
        {
            // Mailed coins would only reach the balance when the next raid ends
            if (IsTarcoin(line))
            {
                tarcoins += line.Count;
            }
            else
            {
                items.AddRange(BuildItems(line));
            }
        }

        if (tarcoins > 0 && saveServer.GetProfile(profileId).CharacterData?.PmcData?.Info is null)
        {
            throw new InvalidOperationException("The player needs a character before they can get TarCoins.");
        }

        if (foundInRaid)
        {
            itemHelper.SetFoundInRaid(items);
        }

        if (items.Count > 0)
        {
            mailSendService.SendSystemMessageToPlayer(profileId, message, items);
        }

        await tarcoinStoreService.CreditAsync(profileId, tarcoins);
        await saveServer.SaveProfileAsync(profileId);

        return mailItemCount;
    }

    private List<Item> BuildItems(GiveItemLine line)
    {
        var option = GetOption(line.Tpl) ?? throw new InvalidOperationException($"You can't give the item {line.Tpl}.");
        var template = itemHelper.GetItem(new MongoId(option.Tpl)).Value!;
        List<Item> items = [];

        if (option.IsPreset)
        {
            var preset = presetHelper.GetDefaultPreset(template.Id)!;

            for (var index = 0; index < line.Count; index++)
            {
                items.AddRange(cloner.Clone(preset.Items)!.ReplaceIDs());
            }

            return items;
        }

        // The mail service fills ammo boxes with their cartridges
        if (itemHelper.IsOfBaseclass(template.Id, BaseClasses.AMMO_BOX) || option.StackMaxSize <= 1)
        {
            for (var index = 0; index < line.Count; index++)
            {
                items.Add(
                    new Item
                    {
                        Id = new MongoId(),
                        Template = template.Id,
                        Upd = itemHelper.GenerateUpdForItem(template),
                    }
                );
            }

            return items;
        }

        var stack = new Item
        {
            Id = new MongoId(),
            Template = template.Id,
            Upd = itemHelper.GenerateUpdForItem(template),
        };
        stack.Upd.StackObjectsCount = line.Count;

        return itemHelper.SplitStack(stack);
    }

    private List<GiveItemOption> GetCatalog()
    {
        lock (_catalogLock)
        {
            if (_catalog is null)
            {
                BuildCatalog();
            }

            return _catalog!;
        }
    }

    private void BuildCatalog()
    {
        var locale = localeService.GetLocaleDb();
        var handbookItems = templateTable.Handbook.Items.ToDictionary(item => item.Id);
        var categoryParents = (templateTable.Handbook.Categories ?? []).ToDictionary(
            category => category.Id,
            category => category.ParentId
        );
        List<GiveItemOption> catalog = [];

        foreach (var template in templateTable.Items.Values)
        {
            if (!IsGiveable(template))
            {
                continue;
            }

            var name = locale.GetValueOrDefault($"{template.Id} Name") ?? template.Properties?.Name ?? template.Id.ToString();
            var shortName = locale.GetValueOrDefault($"{template.Id} ShortName") ?? string.Empty;
            var handbookItem = handbookItems.GetValueOrDefault(template.Id);
            var category = handbookItem is null ? string.Empty : locale.GetValueOrDefault(handbookItem.ParentId.ToString()) ?? string.Empty;
            var rootCategoryId = handbookItem is null ? string.Empty : GetRootCategory(handbookItem.ParentId, categoryParents).ToString();
            var isPreset = !_excludedPresetItems.Contains(template.Id) && presetHelper.GetDefaultPreset(template.Id) is not null;

            catalog.Add(
                new GiveItemOption(
                    template.Id.ToString(),
                    name,
                    shortName,
                    category,
                    Math.Max(1, template.Properties?.StackMaxSize ?? 1),
                    isPreset,
                    rootCategoryId,
                    Math.Max(1, template.Properties?.Width ?? 1),
                    Math.Max(1, template.Properties?.Height ?? 1),
                    handbookItem?.Price ?? 0d
                )
            );
        }

        _catalog = catalog.OrderBy(option => option.Name, StringComparer.OrdinalIgnoreCase).ToList();
        _categories = _catalog
            .Select(option => option.RootCategoryId)
            .Where(id => id.Length > 0)
            .Distinct()
            .Select(id => new GiveItemCategory(id, locale.GetValueOrDefault(id) ?? id))
            .OrderBy(category => string.IsNullOrWhiteSpace(category.Name))
            .ThenBy(category => category.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static MongoId GetRootCategory(MongoId categoryId, Dictionary<MongoId, MongoId?> categoryParents)
    {
        var current = categoryId;
        while (categoryParents.GetValueOrDefault(current) is MongoId parent && categoryParents.ContainsKey(parent))
        {
            current = parent;
        }

        return current;
    }

    private bool IsGiveable(TemplateItem template)
    {
        return template.Type != "Node"
            && !string.IsNullOrEmpty(template.Properties?.Prefab?.Path)
            && !template.IsQuestItem()
            && !itemFilterService.IsItemBlacklisted(template.Id)
            && !itemHelper.IsOfBaseclasses(template.Id, _excludedBaseClasses)
            && (
                !itemHelper.IsOfBaseclass(template.Id, BaseClasses.RANDOM_LOOT_CONTAINER)
                || inventoryHelper.CanOpenRandomLootContainer(template)
            );
    }
}
