using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Spt.Tables;
using Insurance = SPTarkov.Server.Core.Models.Eft.Profile.Insurance;

namespace SPTarkov.Server.Core.DisabledModdedContent.Handlers;

[Injectable]
public sealed class InsuranceContentHandler(DisabledModdedItemHelper itemHelper, TradersTable tradersTable)
    : AbstractDisabledModdedContentHandler
{
    public override string HandlerName
    {
        get { return "insurance"; }
    }

    // Insured items can only be matched up again once the items are back in the inventory
    public override IEnumerable<Type> PrerequisiteHandlers { get; } = [typeof(InventoryContentHandler)];

    public override bool CanStore(SptProfile profile, DisabledModdedContentContext context)
    {
        return (
                profile.InsuranceList?.Any(package =>
                    !tradersTable.ContainsKey(package.TraderId) || itemHelper.HasMissingItem(package.Items)
                )
                ?? false
            ) || HasInsuranceOfMissingTrader(profile.CharacterData!.PmcData!.InsuredItems);
    }

    public override void Store(SptProfile profile, DisabledModdedContentContext context)
    {
        var section = context.GetSection<DisabledInsuranceSection>(HandlerName) ?? new DisabledInsuranceSection();
        var insuredItems = profile.CharacterData!.PmcData!.InsuredItems;

        foreach (var package in profile.InsuranceList?.Where(package => !tradersTable.ContainsKey(package.TraderId)).ToList() ?? [])
        {
            section.Packages.Add(new DisabledInsurancePackage { StoredAt = context.Timestamp, Package = package });
            profile.InsuranceList!.Remove(package);
            context.ReportStored(DisabledModdedContentCategory.Insurance, package.TraderId.ToString());
        }

        foreach (var package in profile.InsuranceList ?? [])
        {
            ExtractMissingItems(package, context);
        }

        TakeInsuranceOfMissingTraders(insuredItems, section);
        SaveSection(section, context);
    }

    // Items coming back from storage bring their insurance along, which can name a trader that is still missing
    public override bool CanRestore(SptProfile profile, DisabledModdedContentContext context)
    {
        return base.CanRestore(profile, context) || HasInsuranceOfMissingTrader(profile.CharacterData!.PmcData!.InsuredItems);
    }

    public override void Restore(SptProfile profile, DisabledModdedContentContext context)
    {
        var section = context.GetSection<DisabledInsuranceSection>(HandlerName) ?? new DisabledInsuranceSection();
        var pmcData = profile.CharacterData!.PmcData!;
        TakeInsuranceOfMissingTraders(pmcData.InsuredItems, section);

        foreach (var stored in section.Packages.Where(stored => tradersTable.ContainsKey(stored.Package.TraderId)).ToList())
        {
            // Pause the return timer so the player still has to wait for what was left of it
            stored.Package.ScheduledTime += (int)(context.Timestamp - stored.StoredAt);
            ExtractMissingItems(stored.Package, context);

            profile.InsuranceList ??= [];
            profile.InsuranceList.Add(stored.Package);
            section.Packages.Remove(stored);
            context.ReportRestored(DisabledModdedContentCategory.Insurance, stored.Package.TraderId.ToString());
        }

        foreach (var insured in section.InsuredItems.Where(insured => tradersTable.ContainsKey(insured.TId)).ToList())
        {
            // Insurance of an item that is still stored travels with the item and comes back when it does
            var storedWith = context.StoredItems.FirstOrDefault(assembly => assembly.Items.Any(item => item.Id == insured.ItemId));
            if (storedWith is not null)
            {
                storedWith.InsuredItems ??= [];
                storedWith.InsuredItems.Add(insured);
            }
            else if (pmcData.Inventory!.Items!.Any(item => item.Id == insured.ItemId))
            {
                pmcData.InsuredItems?.Add(insured);
            }

            section.InsuredItems.Remove(insured);
        }

        SaveSection(section, context);
    }

    public override void Purge(SptProfile profile, DisabledModdedContentContext context)
    {
        var section = context.GetSection<DisabledInsuranceSection>(HandlerName);
        foreach (var stored in section?.Packages ?? [])
        {
            context.StoredItems.AddRange(DisabledItemAssemblyExtensions.SplitIntoRescuedAssemblies(stored.Package.Items));
        }

        context.RemoveSection(HandlerName);
    }

    private bool HasInsuranceOfMissingTrader(List<InsuredItem>? insuredItems)
    {
        return insuredItems?.Any(insured => !tradersTable.ContainsKey(insured.TId)) ?? false;
    }

    private void TakeInsuranceOfMissingTraders(List<InsuredItem>? insuredItems, DisabledInsuranceSection section)
    {
        section.InsuredItems.AddRange(insuredItems?.Where(insured => !tradersTable.ContainsKey(insured.TId)) ?? []);
        insuredItems?.RemoveAll(insured => !tradersTable.ContainsKey(insured.TId));
    }

    private void ExtractMissingItems(Insurance package, DisabledModdedContentContext context)
    {
        if (package.Items is null)
        {
            return;
        }

        context.AddStoredItems(itemHelper.ExtractMissingItems(package.Items).Stored);
    }

    private void SaveSection(DisabledInsuranceSection section, DisabledModdedContentContext context)
    {
        SaveOrRemoveSection(context, section, section.Packages.Count == 0 && section.InsuredItems.Count == 0);
    }
}
