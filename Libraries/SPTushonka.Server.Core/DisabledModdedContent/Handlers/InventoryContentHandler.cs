using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Migration.Migrations.Fixes;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Inventory;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Ragfair;

namespace SPTarkov.Server.Core.DisabledModdedContent.Handlers;

[Injectable]
public sealed class InventoryContentHandler(
    DisabledModdedItemHelper itemHelper,
    InventoryHelper inventoryHelper,
    TemplateTable templateTable,
    HideoutTable hideoutTable,
    RagfairOfferService ragfairOfferService
) : AbstractDisabledModdedContentHandler
{
    public override string HandlerName
    {
        get { return "inventory"; }
    }

    public override bool CanStore(SptProfile profile, DisabledModdedContentContext context)
    {
        var pmcData = profile.CharacterData!.PmcData!;

        return itemHelper.HasMissingItem(pmcData.Inventory?.Items) || GetMisplacedItems(pmcData).Count > 0;
    }

    public override void Store(SptProfile profile, DisabledModdedContentContext context)
    {
        var pmcData = profile.CharacterData!.PmcData!;
        var items = pmcData.Inventory!.Items!;
        var stashId = pmcData.Inventory.Stash!.Value.ToString();

        ReplaceMissingStash(pmcData, context);
        var stashSize = inventoryHelper.GetStashSize(pmcData);
        var extraction = itemHelper.ExtractMissingItems(items);

        foreach (var assembly in extraction.Stored)
        {
            MoveItemReferencesToAssembly(pmcData, assembly);

            if (itemHelper.IsPockets(assembly.Items[0]))
            {
                PutDefaultPocketsInPlaceOf(pmcData, assembly);
            }

            // Missing parts leave the size unknown, so only the cell the item starts in is checked against the stash
            var location = assembly.Items[0].GetParsedLocation();
            assembly.WaitsForStash =
                assembly.Items[0].ParentId == stashId
                && location?.X is not null
                && location.Y is not null
                && (location.X >= stashSize.Width || location.Y >= stashSize.Height);
        }

        context.AddStoredItems(extraction.Stored);

        foreach (var root in extraction.Rescued)
        {
            context.StoredItems.Add(TakeOutOfInventory(pmcData, root));
        }

        // Runs after the extraction because measuring an item needs every template on it
        MoveMisplacedItems(pmcData, context);
    }

    public override bool CanRestore(SptProfile profile, DisabledModdedContentContext context)
    {
        return GetReturnedStash(context) is not null || context.StoredItems.Any(assembly => !itemHelper.HasMissingItem(assembly.Items));
    }

    public override void Restore(SptProfile profile, DisabledModdedContentContext context)
    {
        var pmcData = profile.CharacterData!.PmcData!;
        PutStashBack(pmcData, context);

        var pending = context.StoredItems.Where(assembly => !itemHelper.HasMissingItem(assembly.Items)).ToList();

        foreach (var stack in pending.Where(IsOverMaxStackSize).ToList())
        {
            pending.Remove(stack);
            pending.AddRange(SplitStack(stack, context));
        }

        foreach (var pockets in pending.Where(assembly => assembly.ReplacedBy is not null).ToList())
        {
            pending.Remove(pockets);
            SwapPocketsBack(pmcData, pockets, pending, context);
        }

        // Repeats because a stored case has to be back before the stored items that were inside it can return to it
        int placedCount;
        do
        {
            placedCount = pending.RemoveAll(assembly =>
            {
                if (!IsOriginalSpotFree(pmcData, assembly))
                {
                    return false;
                }

                AddToInventory(pmcData, assembly, context, true);

                return true;
            });
        } while (placedCount > 0);

        // Items outside the stash only go back into their own cells, or into free stash space once purged
        var held = pending.Where(assembly => assembly.WaitsForStash && !FitsStash(pmcData, assembly)).ToList();
        pending.RemoveAll(held.Contains);

        var stashId = pmcData.Inventory!.Stash!.Value;
        foreach (var assembly in held.Where(assembly => context.Purged && TryMoveTo(pmcData, assembly, stashId, inventoryHelper.GetStashSlotMap(pmcData))))
        {
            AddToInventory(pmcData, assembly, context, false);
        }

        // Free stash space comes first, so the sorting table only gets what has no room anywhere
        var sortingTableId = pmcData.Inventory.SortingTable!.Value;
        foreach (
            var assembly in pending.Where(assembly =>
                TryMoveTo(pmcData, assembly, stashId, inventoryHelper.GetStashSlotMap(pmcData))
                || TryMoveTo(pmcData, assembly, sortingTableId, inventoryHelper.GetSortingTableSlotMap(pmcData))
            )
        )
        {
            AddToInventory(pmcData, assembly, context, false);
        }
    }

    private bool IsOverMaxStackSize(DisabledItemAssembly assembly)
    {
        var root = assembly.Items[0];

        return root.Upd?.StackObjectsCount > Math.Max(templateTable.Items[root.Template].Properties?.StackMaxSize ?? 1, 1);
    }

    // Flea offers keep every listed copy in one stack, so it is split up the way a returned offer is
    private List<DisabledItemAssembly> SplitStack(DisabledItemAssembly stack, DisabledModdedContentContext context)
    {
        var pieces = DisabledItemAssemblyExtensions.SplitIntoRescuedAssemblies(ragfairOfferService.UnstackOfferItems(stack.Items));
        context.StoredItems.Remove(stack);
        context.StoredItems.AddRange(pieces);

        if (!stack.Rescued)
        {
            context.ReportRestored(DisabledModdedContentCategory.Items, stack.Items[0].Template.ToString());
        }

        return pieces;
    }

    private void ReplaceMissingStash(PmcData pmcData, DisabledModdedContentContext context)
    {
        var stash = pmcData.Inventory!.Items!.FirstOrDefault(item => item.Id == pmcData.Inventory.Stash);
        if (stash is null || !itemHelper.IsItemMissing(stash.Template))
        {
            return;
        }

        var section = context.GetSection<DisabledInventorySection>(HandlerName) ?? new DisabledInventorySection();
        section.Stash ??= new DisabledCustomisationChoice { Original = stash.Template };
        section.Stash.ReplacedWith = GetReplacementStashTemplate(pmcData);
        stash.Template = section.Stash.ReplacedWith.Value;

        context.SetSection(HandlerName, section);
        context.ReportStored(DisabledModdedContentCategory.Items, section.Stash.Original.ToString());
    }

    // Each stash level's bonus names the stash template for that level, so this is the stash the hideout would give
    private MongoId GetReplacementStashTemplate(PmcData pmcData)
    {
        var level = pmcData.Hideout?.Areas?.FirstOrDefault(area => area.Type == HideoutAreas.Stash)?.Level ?? 0;
        var stages = hideoutTable.Areas.FirstOrDefault(area => area.Type == HideoutAreas.Stash)?.Stages ?? [];

        return stages
                .Where(stage => int.Parse(stage.Key) <= level)
                .OrderByDescending(stage => int.Parse(stage.Key))
                .SelectMany(stage => stage.Value.Bonuses ?? [])
                .FirstOrDefault(bonus =>
                    bonus.Type == BonusType.StashSize && bonus.TemplateId is not null && !itemHelper.IsItemMissing(bonus.TemplateId.Value)
                )
                ?.TemplateId ?? ItemTpl.STASH_STANDARD_STASH_10X30;
    }

    private void MoveMisplacedItems(PmcData pmcData, DisabledModdedContentContext context)
    {
        var inventory = pmcData.Inventory!;
        var items = inventory.Items!;
        var stashId = inventory.Stash!.Value.ToString();
        var stash = items.First(item => item.Id == inventory.Stash);
        var stashGrids = templateTable.Items[stash.Template].Properties?.Grids?.Select(grid => grid.Name).ToHashSet() ?? [];
        var moved = new HashSet<Item>(ReferenceEqualityComparer.Instance);
        var misplaced = GetMisplacedItems(pmcData);
        var unplaced = new HashSet<Item>(misplaced, ReferenceEqualityComparer.Instance);

        foreach (var item in misplaced.Where(item => !moved.Contains(item)))
        {
            // The game puts a built in insert back by itself whenever its slot exists
            if (itemHelper.IsBuiltInInsert(item.Template))
            {
                items.Remove(item);
                continue;
            }

            // Outside the stash grid means the stash got smaller, so the item waits for its own cells instead of moving
            if (item.ParentId == stashId && stashGrids.Contains(item.SlotId))
            {
                var held = new DisabledItemAssembly { Items = items.GetItemWithChildren(item.Id), WaitsForStash = true };
                var heldItems = new HashSet<Item>(held.Items, ReferenceEqualityComparer.Instance);
                items.RemoveAll(heldItems.Contains);
                moved.UnionWith(held.Items);

                MoveItemReferencesToAssembly(pmcData, held);
                context.AddStoredItems([held]);
                continue;
            }

            var parent = items.First(parent => parent.Id.ToString() == item.ParentId);
            context.ReportMoved(DisabledModdedContentCategory.Items, $"{item.Template} ({item.SlotId} on {parent.Template})");

            if (TryMoveWithinContainer(pmcData, item, parent, unplaced))
            {
                unplaced.Remove(item);
                continue;
            }

            // Whatever has no room left in its container goes to free stash space, then the sorting table, when restored
            var detached = TakeOutOfInventory(pmcData, item);
            moved.UnionWith(detached.Items);
            context.StoredItems.Add(detached);
        }
    }

    // Matches the game's own load check, which leaves out anything whose slot or grid is gone or that sits outside its grid
    private List<Item> GetMisplacedItems(PmcData pmcData)
    {
        var items = pmcData.Inventory!.Items!;
        var itemsById = new Dictionary<string, Item>(items.Count);
        foreach (var item in items)
        {
            itemsById.TryAdd(item.Id.ToString(), item);
        }

        var hash = items.GetInventoryItemHash();

        // Deepest first, so an item that no longer fits a container is handled before that container is moved and takes it along
        return items
            .Where(item => item.ParentId is not null && itemsById.TryGetValue(item.ParentId, out var parent) && !FitsParent(item, parent, hash, pmcData))
            .OrderByDescending(item => CountParents(item, itemsById))
            .ToList();
    }

    private static int CountParents(Item item, Dictionary<string, Item> itemsById)
    {
        var count = 0;
        // Capped because a profile can hold circular parent references until the fixer runs at game start
        for (var current = item; current.ParentId is not null && count < itemsById.Count; count++)
        {
            if (!itemsById.TryGetValue(current.ParentId, out var parent))
            {
                break;
            }

            current = parent;
        }

        return count;
    }

    private bool FitsParent(Item item, Item parent, InventoryItemHash hash, PmcData pmcData)
    {
        if (!templateTable.Items.TryGetValue(parent.Template, out var parentTemplate))
        {
            return true;
        }

        var properties = parentTemplate.Properties;
        var grid = properties?.Grids?.FirstOrDefault(grid => grid.Name == item.SlotId);
        if (grid is null)
        {
            return (properties?.Slots ?? []).Concat(properties?.Chambers ?? []).Concat(properties?.Cartridges ?? []).Any(slot => slot.Name == item.SlotId)
                || (properties?.StackSlots?.Any(slot => slot.Name == item.SlotId) ?? false);
        }

        var location = item.GetParsedLocation();
        if (!itemHelper.HasGridLocation(item) || location?.X is null || location.Y is null)
        {
            return true;
        }

        var gridSize =
            parent.Id == pmcData.Inventory!.Stash
                ? inventoryHelper.GetStashSize(pmcData)
                : new ItemSize { Width = grid.Properties?.CellsH ?? 0, Height = grid.Properties?.CellsV ?? 0 };

        // A grid without a size grows to fit, like the sorting table's
        if (gridSize.Width == 0 || gridSize.Height == 0)
        {
            return true;
        }

        var itemSize = inventoryHelper.GetItemSizeFromHash(item.Template, item.Id, hash);
        var footprintWidth = location.IsVertical() ? itemSize.Height : itemSize.Width;
        var footprintHeight = location.IsVertical() ? itemSize.Width : itemSize.Height;

        return location.X.Value + footprintWidth <= gridSize.Width && location.Y.Value + footprintHeight <= gridSize.Height;
    }

    private DisabledCustomisationChoice? GetReturnedStash(DisabledModdedContentContext context)
    {
        var replaced = context.GetSection<DisabledInventorySection>(HandlerName)?.Stash;

        return replaced is not null && !itemHelper.IsItemMissing(replaced.Original) ? replaced : null;
    }

    private void PutStashBack(PmcData pmcData, DisabledModdedContentContext context)
    {
        var returned = GetReturnedStash(context);
        if (returned is null)
        {
            return;
        }

        // A stash upgraded in the hideout since keeps the upgrade
        var stash = pmcData.Inventory!.Items!.FirstOrDefault(item => item.Id == pmcData.Inventory.Stash);
        if (stash is not null && stash.Template == returned.ReplacedWith)
        {
            stash.Template = returned.Original;
            context.ReportRestored(DisabledModdedContentCategory.Items, returned.Original.ToString());
        }

        context.RemoveSection(HandlerName);
    }

    private DisabledItemAssembly TakeOutOfInventory(PmcData pmcData, Item root)
    {
        var items = pmcData.Inventory!.Items!;
        var rootItems = items.GetItemWithChildren(root.Id);
        var removed = new HashSet<Item>(rootItems, ReferenceEqualityComparer.Instance);
        items.RemoveAll(removed.Contains);

        root.ParentId = null;
        root.SlotId = null;
        root.Location = null;

        var assembly = new DisabledItemAssembly { Items = rootItems, Rescued = true };
        MoveItemReferencesToAssembly(pmcData, assembly);

        return assembly;
    }

    private static void PutDefaultPocketsInPlaceOf(PmcData pmcData, DisabledItemAssembly assembly)
    {
        var storedPockets = assembly.Items[0];
        var isUnheard =
            string.Equals(pmcData.Info?.GameVersion, "unheard_edition", StringComparison.OrdinalIgnoreCase)
            || (pmcData.Quests?.Any(quest => quest.QId == QuestTpl.OLD_PATTERNS && quest.Status == QuestStatusEnum.Success) ?? false);
        var replacement = new Item
        {
            Id = new MongoId(),
            Template = isUnheard ? InvalidPocketFix.UNHEARD_POCKETS : InvalidPocketFix.DEFAULT_POCKETS,
            ParentId = storedPockets.ParentId,
            SlotId = storedPockets.SlotId,
        };

        pmcData.Inventory!.Items!.Add(replacement);
        assembly.ReplacedBy = replacement.Id;
    }

    private void SwapPocketsBack(
        PmcData pmcData,
        DisabledItemAssembly pockets,
        List<DisabledItemAssembly> pending,
        DisabledModdedContentContext context
    )
    {
        var items = pmcData.Inventory!.Items!;
        var replacement = items.FirstOrDefault(item => item.Id == pockets.ReplacedBy);
        if (replacement is null)
        {
            context.StoredItems.Remove(pockets);

            return;
        }

        // Whatever the player put in the default pockets since would not fit the grids of the pockets coming back
        var replacementId = replacement.Id.ToString();
        foreach (var child in items.Where(item => item.ParentId == replacementId).ToList())
        {
            var contents = TakeOutOfInventory(pmcData, child);
            context.StoredItems.Add(contents);
            pending.Add(contents);
        }

        items.Remove(replacement);
        AddToInventory(pmcData, pockets, context, true);
    }

    private void MoveItemReferencesToAssembly(PmcData pmcData, DisabledItemAssembly assembly)
    {
        var ids = assembly.Items.Select(item => item.Id).ToHashSet();
        var inventory = pmcData.Inventory!;

        assembly.InsuredItems = pmcData.InsuredItems?.Where(insured => IsInSet(insured.ItemId, ids)).ToList();
        pmcData.InsuredItems?.RemoveAll(insured => IsInSet(insured.ItemId, ids));

        assembly.FastPanel = inventory
            .FastPanel?.Where(slot => ids.Contains(slot.Value))
            .ToDictionary(slot => slot.Key, slot => slot.Value);
        foreach (var slot in assembly.FastPanel ?? [])
        {
            inventory.FastPanel!.Remove(slot.Key);
        }

        assembly.FavoriteItems = inventory.FavoriteItems?.Where(ids.Contains).ToList();
        inventory.FavoriteItems = inventory.FavoriteItems?.Where(id => !ids.Contains(id)).ToList();
    }

    private static bool IsInSet(MongoId? id, HashSet<MongoId> ids)
    {
        return id is not null && ids.Contains(id.Value);
    }

    private bool IsOriginalSpotFree(PmcData pmcData, DisabledItemAssembly assembly)
    {
        var root = assembly.Items[0];
        var items = pmcData.Inventory!.Items!;
        var parent = root.ParentId is null ? null : items.FirstOrDefault(item => item.Id.ToString() == root.ParentId);
        if (parent is null)
        {
            return false;
        }

        if (!itemHelper.HasGridLocation(root))
        {
            return !items.Any(item => item.ParentId == root.ParentId && item.SlotId == root.SlotId);
        }

        var gridMap = GetGridMap(pmcData, parent, root.SlotId);
        var location = root.GetParsedLocation();
        if (gridMap is null || location?.X is null || location.Y is null)
        {
            return false;
        }

        var itemSize = inventoryHelper.GetItemSizeFromHash(root.Template, root.Id, assembly.Items.GetInventoryItemHash());
        var footprintWidth = location.IsVertical() ? itemSize.Height : itemSize.Width;
        var footprintHeight = location.IsVertical() ? itemSize.Width : itemSize.Height;

        return gridMap.CanItemBePlacedInContainerAtPosition(location.Y.Value, location.X.Value, footprintWidth, footprintHeight);
    }

    private bool FitsStash(PmcData pmcData, DisabledItemAssembly assembly)
    {
        var stash = pmcData.Inventory!.Items!.First(item => item.Id == pmcData.Inventory.Stash);

        return FitsParent(assembly.Items[0], stash, assembly.Items.GetInventoryItemHash(), pmcData);
    }

    private int[,]? GetGridMap(PmcData pmcData, Item parent, string? gridName)
    {
        var inventory = pmcData.Inventory!;
        if (parent.Id == inventory.Stash)
        {
            return inventoryHelper.GetStashSlotMap(pmcData);
        }

        if (parent.Id == inventory.SortingTable)
        {
            return inventoryHelper.GetSortingTableSlotMap(pmcData);
        }

        var grid = templateTable.Items[parent.Template].Properties?.Grids?.FirstOrDefault(grid => grid.Name == gridName);
        if (grid?.Properties?.CellsH is null || grid.Properties.CellsV is null)
        {
            return null;
        }

        // Rigs and backpacks have several grids and each one holds its own items
        var parentId = parent.Id.ToString();
        var itemsInThisGrid = inventory.Items!.Where(item => item.ParentId != parentId || item.SlotId == gridName);

        return inventoryHelper.GetContainerMap(grid.Properties.CellsH.Value, grid.Properties.CellsV.Value, itemsInThisGrid, parent.Id);
    }

    private bool TryMoveTo(PmcData pmcData, DisabledItemAssembly assembly, MongoId containerId, int[,] containerMap)
    {
        var root = assembly.Items[0];
        var itemSize = inventoryHelper.GetItemSizeFromHash(root.Template, root.Id, assembly.Items.GetInventoryItemHash());

        return TryPlace(root, itemSize, containerId.ToString(), "hideout", containerMap);
    }

    // Only the grid the item was already in, because the other grids of a rig can take different items
    private bool TryMoveWithinContainer(PmcData pmcData, Item item, Item parent, HashSet<Item> unplaced)
    {
        var items = pmcData.Inventory!.Items!;
        var grid = templateTable.Items[parent.Template].Properties?.Grids?.FirstOrDefault(grid => grid.Name == item.SlotId);
        var width = grid?.Properties?.CellsH ?? 0;
        var height = grid?.Properties?.CellsV ?? 0;
        if (!itemHelper.HasGridLocation(item) || parent.Id == pmcData.Inventory.Stash || width <= 0 || height <= 0)
        {
            return false;
        }

        // Other items still outside the grid would be logged as errors while mapping it
        var parentId = parent.Id.ToString();
        var itemsInThisGrid = items.Where(other => !unplaced.Contains(other) && (other.ParentId != parentId || other.SlotId == item.SlotId));
        var itemSize = inventoryHelper.GetItemSizeFromHash(item.Template, item.Id, items.GetItemWithChildren(item.Id).GetInventoryItemHash());

        return TryPlace(item, itemSize, parentId, item.SlotId!, inventoryHelper.GetContainerMap(width, height, itemsInThisGrid, parent.Id));
    }

    private static bool TryPlace(Item root, ItemSize itemSize, string containerId, string gridName, int[,] containerMap)
    {
        var freeSlot = containerMap.FindSlotForItem(itemSize.Width, itemSize.Height);
        if (freeSlot.Success != true)
        {
            return false;
        }

        root.ParentId = containerId;
        root.SlotId = gridName;
        root.Location = new ItemLocation
        {
            X = freeSlot.X,
            Y = freeSlot.Y,
            R = freeSlot.Rotation == true ? ItemRotation.Vertical : ItemRotation.Horizontal,
            Rotation = freeSlot.Rotation,
        };

        return true;
    }

    private void AddToInventory(PmcData pmcData, DisabledItemAssembly assembly, DisabledModdedContentContext context, bool inOriginalSpot)
    {
        var inventory = pmcData.Inventory!;
        inventory.Items!.AddRange(assembly.Items);
        pmcData.InsuredItems?.AddRange(assembly.InsuredItems ?? []);

        // Quick slots can only use items the player is carrying, which nothing in the stash or on the sorting table is
        foreach (var slot in inOriginalSpot ? assembly.FastPanel ?? [] : [])
        {
            inventory.FastPanel?.TryAdd(slot.Key, slot.Value);
        }

        inventory.FavoriteItems = (inventory.FavoriteItems ?? []).Union(assembly.FavoriteItems ?? []).ToList();
        context.StoredItems.Remove(assembly);

        if (!inOriginalSpot)
        {
            context.ReportMovedToFreeSpace();
        }

        if (!assembly.Rescued)
        {
            context.ReportRestored(DisabledModdedContentCategory.Items, assembly.Items[0].Template.ToString());
        }
    }
}
