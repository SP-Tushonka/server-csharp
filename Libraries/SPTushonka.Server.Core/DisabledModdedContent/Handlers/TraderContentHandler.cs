using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace SPTarkov.Server.Core.DisabledModdedContent.Handlers;

[Injectable]
public sealed class TraderContentHandler(TradersTable tradersTable) : AbstractDisabledModdedContentHandler
{
    public override string HandlerName
    {
        get { return "traders"; }
    }

    public override bool CanStore(SptProfile profile, DisabledModdedContentContext context)
    {
        return HasMissingTrader(profile.CharacterData!.PmcData!.TradersInfo)
            || HasMissingTrader(profile.CharacterData.ScavData!.TradersInfo)
            || HasMissingTrader(profile.TraderPurchases);
    }

    public override void Store(SptProfile profile, DisabledModdedContentContext context)
    {
        var section = context.GetSection<DisabledTraderSection>(HandlerName) ?? new DisabledTraderSection();

        foreach (var traderId in MoveMissingTraders(profile.CharacterData!.PmcData!.TradersInfo, section.Pmc))
        {
            context.ReportStored(DisabledModdedContentCategory.Traders, traderId.ToString());
        }

        MoveMissingTraders(profile.CharacterData.ScavData!.TradersInfo, section.Scav);

        // Purchase limits reset with the trader's next restock, and stale ones restored after startup would outlive it
        foreach (var traderId in profile.TraderPurchases?.Keys.Where(traderId => !tradersTable.ContainsKey(traderId)).ToList() ?? [])
        {
            profile.TraderPurchases!.Remove(traderId);
        }

        SaveOrRemoveSection(context, section, section.Pmc.Count == 0 && section.Scav.Count == 0);
    }

    public override void Restore(SptProfile profile, DisabledModdedContentContext context)
    {
        var section = context.GetSection<DisabledTraderSection>(HandlerName)!;

        foreach (var traderId in RestoreTraders(section.Pmc, profile.CharacterData!.PmcData!.TradersInfo))
        {
            context.ReportRestored(DisabledModdedContentCategory.Traders, traderId.ToString());
        }

        RestoreTraders(section.Scav, profile.CharacterData.ScavData!.TradersInfo);

        SaveOrRemoveSection(context, section, section.Pmc.Count == 0 && section.Scav.Count == 0);
    }

    private bool HasMissingTrader<T>(Dictionary<MongoId, T>? traders)
    {
        return traders?.Keys.Any(traderId => !tradersTable.ContainsKey(traderId)) ?? false;
    }

    private List<MongoId> MoveMissingTraders<T>(Dictionary<MongoId, T>? source, Dictionary<MongoId, T> stored)
    {
        var missingTraderIds = source?.Keys.Where(traderId => !tradersTable.ContainsKey(traderId)).ToList() ?? [];
        foreach (var traderId in missingTraderIds)
        {
            stored[traderId] = source![traderId];
            source.Remove(traderId);
        }

        return missingTraderIds;
    }

    private List<MongoId> RestoreTraders<T>(Dictionary<MongoId, T> stored, Dictionary<MongoId, T>? target)
    {
        var returnedTraderIds = stored.Keys.Where(tradersTable.ContainsKey).ToList();
        foreach (var traderId in returnedTraderIds)
        {
            if (target is not null)
            {
                target[traderId] = stored[traderId];
            }

            stored.Remove(traderId);
        }

        return returnedTraderIds;
    }
}
