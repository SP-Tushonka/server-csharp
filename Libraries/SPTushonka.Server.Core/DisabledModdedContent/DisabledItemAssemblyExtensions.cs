using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace SPTarkov.Server.Core.DisabledModdedContent;

public static class DisabledItemAssemblyExtensions
{
    /// <summary>
    ///     Create a rescued assembly from part of a stored one, keeping the insurance, quick slots and favourites of the
    ///     items it holds
    /// </summary>
    /// <param name="source">Assembly the items came from</param>
    /// <param name="items">Items of the new assembly, root first</param>
    /// <returns>New assembly flagged as rescued</returns>
    public static DisabledItemAssembly CreatePiece(this DisabledItemAssembly source, List<Item> items)
    {
        var ids = items.Select(item => item.Id).ToHashSet();

        return new DisabledItemAssembly
        {
            Items = items,
            Rescued = true,
            WaitsForStash = source.WaitsForStash,
            InsuredItems = source.InsuredItems?.Where(insured => insured.ItemId is not null && ids.Contains(insured.ItemId.Value)).ToList(),
            FastPanel = source.FastPanel?.Where(slot => ids.Contains(slot.Value)).ToDictionary(slot => slot.Key, slot => slot.Value),
            FavoriteItems = source.FavoriteItems?.Where(ids.Contains).ToList(),
        };
    }

    /// <summary>
    ///     Split a flat list of mail or insurance items into one assembly per root item, ready to go into free space
    /// </summary>
    /// <param name="items">Items to split</param>
    /// <returns>One assembly for every item whose parent is not in the list</returns>
    public static List<DisabledItemAssembly> SplitIntoRescuedAssemblies(List<Item>? items)
    {
        if (items is null)
        {
            return [];
        }

        var ids = items.Select(item => item.Id.ToString()).ToHashSet();
        var roots = items.Where(item => item.ParentId is null || !ids.Contains(item.ParentId)).ToList();
        var assemblies = new List<DisabledItemAssembly>(roots.Count);

        foreach (var root in roots)
        {
            var rootItems = items.GetItemWithChildren(root.Id);
            root.ParentId = null;
            root.SlotId = null;
            root.Location = null;
            assemblies.Add(new DisabledItemAssembly { Items = rootItems, Rescued = true });
        }

        return assemblies;
    }
}
