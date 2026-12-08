using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Models.Eft.Profile;

namespace SPTarkov.Server.Core.DisabledModdedContent.Handlers;

/// <summary>
///     Discards missing items from the player scav without storing them, the scav gets regenerated after every raid anyway
/// </summary>
[Injectable]
public sealed class ScavInventoryContentHandler(DisabledModdedItemHelper itemHelper) : AbstractDisabledModdedContentHandler
{
    public override string HandlerName
    {
        get { return "scavInventory"; }
    }

    public override bool CanStore(SptProfile profile, DisabledModdedContentContext context)
    {
        return itemHelper.HasMissingItem(profile.CharacterData!.ScavData!.Inventory?.Items);
    }

    public override void Store(SptProfile profile, DisabledModdedContentContext context)
    {
        var items = profile.CharacterData!.ScavData!.Inventory!.Items!;

        foreach (var root in itemHelper.ExtractMissingItems(items).Rescued)
        {
            var orphanedIds = items.GetItemWithChildren(root.Id).Select(item => item.Id).ToHashSet();
            items.RemoveAll(item => orphanedIds.Contains(item.Id));
        }
    }
}
