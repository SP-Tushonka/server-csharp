using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;

namespace SPTarkov.Server.Core.DisabledModdedContent.Handlers;

[Injectable]
public sealed class BtrDeliveryContentHandler(DisabledModdedItemHelper itemHelper) : AbstractDisabledModdedContentHandler
{
    public override string HandlerName
    {
        get { return "btrDeliveries"; }
    }

    public override bool CanStore(SptProfile profile, DisabledModdedContentContext context)
    {
        return profile.BtrDeliveryList?.Any(delivery => itemHelper.HasMissingItem(delivery.Items)) ?? false;
    }

    public override void Store(SptProfile profile, DisabledModdedContentContext context)
    {
        foreach (var delivery in profile.BtrDeliveryList!.Where(delivery => itemHelper.HasMissingItem(delivery.Items)).ToList())
        {
            context.AddStoredItems(itemHelper.ExtractMissingItems(delivery.Items!).Stored);

            if (delivery.Items!.Count == 0)
            {
                profile.BtrDeliveryList!.Remove(delivery);
            }
            else
            {
                delivery.Items = delivery.Items.AdoptOrphanedItems(new MongoId());
            }
        }
    }
}
