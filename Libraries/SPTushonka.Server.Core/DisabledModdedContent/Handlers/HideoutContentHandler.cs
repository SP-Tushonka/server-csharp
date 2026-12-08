using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace SPTarkov.Server.Core.DisabledModdedContent.Handlers;

/// <summary>
///     Clears crafts whose recipe is gone and queues modded items from hideout slots and craft tools
/// </summary>
[Injectable]
public sealed class HideoutContentHandler(DisabledModdedItemHelper itemHelper, HideoutTable hideoutTable)
    : AbstractDisabledModdedContentHandler
{
    public override string HandlerName
    {
        get { return "hideout"; }
    }

    public override bool CanStore(SptProfile profile, DisabledModdedContentContext context)
    {
        var hideout = profile.CharacterData!.PmcData!.Hideout;

        return (
                hideout?.Production?.Any(craft =>
                    craft.Value is not null
                    && (
                        IsRecipeMissing(craft.Key, craft.Value)
                        || itemHelper.HasMissingItem(craft.Value.SptRequiredTools)
                        || itemHelper.HasMissingItem(craft.Value.GivenItemsInStart)
                    )
                )
                ?? false
            ) || GetSlots(hideout).Any(HasMissingItem);
    }

    public override void Store(SptProfile profile, DisabledModdedContentContext context)
    {
        var hideout = profile.CharacterData!.PmcData!.Hideout!;

        foreach (var (productionId, craft) in hideout.Production?.Where(craft => craft.Value is not null).ToList() ?? [])
        {
            if (IsRecipeMissing(productionId, craft!))
            {
                // The craft holds onto the tools it used and only hands them back when it finishes
                var tools = craft!.SptRequiredTools?.Select(tool => new DisabledItemAssembly { Items = [tool], Rescued = true }) ?? [];
                context.StoredItems.AddRange(tools);
                hideout.Production!.Remove(productionId);
                context.ReportRemoved(DisabledModdedContentCategory.Crafts, productionId.ToString());

                continue;
            }

            var missingTools = craft!.SptRequiredTools?.Where(tool => itemHelper.IsItemMissing(tool.Template)).ToList() ?? [];
            context.AddStoredItems(missingTools.Select(tool => new DisabledItemAssembly { Items = [tool] }));
            craft.SptRequiredTools?.RemoveAll(missingTools.Contains);

            // Sacrificed items are already used up, so there is nothing to give back later
            craft.GivenItemsInStart?.RemoveAll(item => itemHelper.IsItemMissing(item.Template));
        }

        foreach (var slot in GetSlots(hideout).Where(HasMissingItem))
        {
            var missingItems = slot.Items!.Where(item => itemHelper.IsItemMissing(item.Template)).ToList();
            context.AddStoredItems(missingItems.Select(item => new DisabledItemAssembly { Items = [item.ConvertToItem()] }));
            slot.Items!.RemoveAll(missingItems.Contains);

            // Hideout code treats a null list as an empty slot and an empty list as a filled one
            if (slot.Items.Count == 0)
            {
                slot.Items = null;
            }
        }
    }

    private bool IsRecipeMissing(MongoId productionId, Production craft)
    {
        if (
            craft.IsCraftOfType(HideoutAreas.ScavCase)
            || craft.IsCraftOfType(HideoutAreas.CircleOfCultists)
            || craft.IsCraftOfType(HideoutAreas.WaterCollector)
            || craft.IsCraftOfType(HideoutAreas.BitcoinFarm)
        )
        {
            return false;
        }

        var production = hideoutTable.Production;

        return !(production.Recipes?.Any(recipe => recipe.Id == productionId) ?? false)
            && !(production.ScavRecipes?.Any(recipe => recipe.Id == productionId) ?? false);
    }

    private static IEnumerable<HideoutSlot> GetSlots(Hideout? hideout)
    {
        return hideout?.Areas?.SelectMany(area => area.Slots ?? []) ?? [];
    }

    private bool HasMissingItem(HideoutSlot slot)
    {
        return slot.Items?.Any(item => itemHelper.IsItemMissing(item.Template)) ?? false;
    }
}
