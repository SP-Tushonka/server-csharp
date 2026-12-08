using System.Text.Json;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace SPTarkov.Server.Core.DisabledModdedContent;

[Injectable]
public class DisabledModdedItemHelper(TemplateTable templateTable, ItemHelper itemHelper)
{
    /// <summary>
    ///     Check whether an item template no longer exists
    /// </summary>
    /// <param name="template">Template to check</param>
    /// <returns>True when it is missing from the item database</returns>
    public bool IsItemMissing(MongoId template)
    {
        return !templateTable.Items.ContainsKey(template);
    }

    /// <summary>
    ///     Check whether an item is armour padding built into its armour, which the game recreates whenever its slot exists
    /// </summary>
    /// <param name="template">Template to check</param>
    /// <returns>True when it is a built in insert</returns>
    public bool IsBuiltInInsert(MongoId template)
    {
        return itemHelper.IsOfBaseclass(template, BaseClasses.BUILT_IN_INSERTS);
    }

    /// <summary>
    ///     Check whether any item in a list has a missing template
    /// </summary>
    /// <param name="items">Items to check</param>
    /// <returns>True when at least one template is missing</returns>
    public bool HasMissingItem(IEnumerable<Item>? items)
    {
        return items?.Any(item => IsItemMissing(item.Template)) ?? false;
    }

    /// <summary>
    ///     Check whether an item sits in a container grid, as opposed to being mounted in a slot or loaded into a magazine
    /// </summary>
    /// <param name="item">Item to check</param>
    /// <returns>True when it has an x/y location</returns>
    public bool HasGridLocation(Item item)
    {
        return item.Location is ItemLocation || (item.Location is JsonElement element && element.ValueKind == JsonValueKind.Object);
    }

    /// <summary>
    ///     Check whether an item is a pair of pockets. Pockets are always their own unit because the player can never be without
    ///     them, and special slot items inside them are loot and not parts
    /// </summary>
    /// <param name="item">Item to check</param>
    /// <returns>True when the item is in a pockets slot</returns>
    public bool IsPockets(Item item)
    {
        return item.SlotId == "Pockets";
    }

    /// <summary>
    ///     Remove every assembly containing a missing item from a flat item list
    /// </summary>
    /// <param name="items">List to remove from</param>
    /// <returns>The removed assemblies and the valid items left behind without a container</returns>
    public DisabledItemExtraction ExtractMissingItems(List<Item> items)
    {
        var extraction = new DisabledItemExtraction();
        if (!HasMissingItem(items))
        {
            return extraction;
        }

        var itemsById = new Dictionary<string, Item>(items.Count);
        foreach (var item in items)
        {
            itemsById.TryAdd(item.Id.ToString(), item);
        }

        var childrenByParent = items.CreateParentIdLookupCache(out _);
        var storedIds = new HashSet<string>();
        var storedItems = new HashSet<Item>(ReferenceEqualityComparer.Instance);
        foreach (var root in items.Where(item => IsAssemblyRoot(item, itemsById)))
        {
            var assembly = GetMountedItems(root, childrenByParent, _ => true, false);
            if (!HasMissingItem(assembly))
            {
                continue;
            }

            extraction.Stored.Add(new DisabledItemAssembly { Items = assembly });
            storedIds.UnionWith(assembly.Select(item => item.Id.ToString()));
            storedItems.UnionWith(assembly);
        }

        extraction.Rescued.AddRange(
            items.Where(item => item.ParentId is not null && storedIds.Contains(item.ParentId) && !storedItems.Contains(item))
        );

        // Removes by reference so an unrelated item sharing a duplicate id stays in the list
        items.RemoveAll(storedItems.Contains);

        return extraction;
    }

    /// <summary>
    ///     Delete the missing pieces of every stored assembly. What remains is queued to go into free space
    /// </summary>
    /// <param name="context">Stored data of the profile</param>
    public void PurgeMissingItems(DisabledModdedContentContext context)
    {
        var remaining = new List<DisabledItemAssembly>();
        foreach (var assembly in context.StoredItems)
        {
            if (!HasMissingItem(assembly.Items))
            {
                remaining.Add(assembly);
                continue;
            }

            var childrenByParent = assembly.Items.CreateParentIdLookupCache(out _);
            var missingIds = assembly.Items.Where(item => IsItemMissing(item.Template)).Select(item => item.Id.ToString()).ToHashSet();
            var root = assembly.Items[0];

            foreach (var piece in assembly.Items.Where(item => IsPurgeSurvivorRoot(item, root, missingIds)).ToList())
            {
                // Mail and insurance assemblies also hold the contents of containers, so those are kept with the piece
                var pieceItems = GetMountedItems(piece, childrenByParent, item => !IsItemMissing(item.Template), true);
                piece.ParentId = null;
                piece.SlotId = null;
                piece.Location = null;
                remaining.Add(assembly.CreatePiece(pieceItems));
            }
        }

        context.StoredItems.Clear();
        context.StoredItems.AddRange(remaining);
    }

    private bool IsPurgeSurvivorRoot(Item item, Item assemblyRoot, HashSet<string> missingIds)
    {
        if (IsItemMissing(item.Template) || IsBuiltInInsert(item.Template))
        {
            return false;
        }

        return item.Id == assemblyRoot.Id || (item.ParentId is not null && missingIds.Contains(item.ParentId));
    }

    private bool IsAssemblyRoot(Item item, Dictionary<string, Item> itemsById)
    {
        // Items without a parent are the stash, equipment and other containers the profile cannot exist without
        if (item.ParentId is null)
        {
            return false;
        }

        if (HasGridLocation(item) || IsPockets(item) || !itemsById.TryGetValue(item.ParentId, out var parent))
        {
            return true;
        }

        return parent.ParentId is null || IsPockets(parent) || IsInventoryRoot(parent);
    }

    // The equipment root and every hideout mannequin hold gear in slots, but each piece of gear is its own unit
    private static bool IsInventoryRoot(Item item)
    {
        return item.Template == ItemTpl.INVENTORY_DEFAULT;
    }

    private List<Item> GetMountedItems(
        Item root,
        Dictionary<string, List<Item>> childrenByParent,
        Func<Item, bool> include,
        bool includeGridContents
    )
    {
        var mounted = new List<Item>();
        var toVisit = new Stack<Item>();
        toVisit.Push(root);

        while (toVisit.Count > 0)
        {
            var current = toVisit.Pop();
            mounted.Add(current);

            if (IsPockets(current) || IsInventoryRoot(current) || !childrenByParent.TryGetValue(current.Id.ToString(), out var children))
            {
                continue;
            }

            foreach (
                var child in children.Where(child =>
                    (includeGridContents || !HasGridLocation(child)) && !IsPockets(child) && include(child)
                )
            )
            {
                toVisit.Push(child);
            }
        }

        return mounted;
    }
}
