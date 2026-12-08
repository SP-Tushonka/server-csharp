using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Services.Ragfair;

namespace SPTarkov.Server.Core.DisabledModdedContent.Handlers;

/// <summary>
///     Cancels player flea offers that contain missing items. The items come back with the mod.
///     Player offers only reach the live flea after startup, so removing them from the profile is enough
/// </summary>
[Injectable]
public sealed class RagfairOfferContentHandler(DisabledModdedItemHelper itemHelper, RagfairOfferService ragfairOfferService)
    : AbstractDisabledModdedContentHandler
{
    public override string HandlerName
    {
        get { return "ragfairOffers"; }
    }

    public override bool CanStore(SptProfile profile, DisabledModdedContentContext context)
    {
        return profile.CharacterData!.PmcData!.RagfairInfo?.Offers?.Any(offer => itemHelper.HasMissingItem(offer.Items)) ?? false;
    }

    public override void Store(SptProfile profile, DisabledModdedContentContext context)
    {
        var offers = profile.CharacterData!.PmcData!.RagfairInfo!.Offers!;

        foreach (var offer in offers.Where(offer => itemHelper.HasMissingItem(offer.Items)).ToList())
        {
            if (offer.Items![0].Upd is not null)
            {
                ragfairOfferService.SetUnsoldStackCount(offer);
            }

            context.AddStoredItems(
                DisabledItemAssemblyExtensions.SplitIntoRescuedAssemblies(offer.Items).Select(assembly => assembly with { Rescued = false })
            );
            offers.Remove(offer);
        }
    }
}
