using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace SPTarkov.Server.Core.DisabledModdedContent.Handlers;

/// <summary>
///     Stores progress in mastering groups that no longer exist. The game drops unknown groups and raid end saves the skills
///     it sends back, which would wipe that progress after one raid
/// </summary>
[Injectable]
public sealed class MasteringContentHandler(GlobalTable globalTable) : AbstractDisabledModdedContentHandler
{
    public const string SectionName = "mastering";

    public override string HandlerName
    {
        get { return SectionName; }
    }

    public override bool CanStore(SptProfile profile, DisabledModdedContentContext context)
    {
        var groups = GetGroupNames();

        return HasMissingGroup(profile.CharacterData!.PmcData!.Skills, groups)
            || HasMissingGroup(profile.CharacterData.ScavData!.Skills, groups);
    }

    public override void Store(SptProfile profile, DisabledModdedContentContext context)
    {
        var groups = GetGroupNames();
        var section = context.GetSection<DisabledMasteringSection>(HandlerName) ?? new DisabledMasteringSection();

        foreach (var mastery in MoveMissingGroups(profile.CharacterData!.PmcData!.Skills, groups, section.Pmc))
        {
            context.ReportStored(DisabledModdedContentCategory.Mastering, mastery.Id);
        }

        MoveMissingGroups(profile.CharacterData.ScavData!.Skills, groups, section.Scav);

        SaveOrRemoveSection(context, section, section.Pmc.Count == 0 && section.Scav.Count == 0);
    }

    public override void Restore(SptProfile profile, DisabledModdedContentContext context)
    {
        var groups = GetGroupNames();
        var section = context.GetSection<DisabledMasteringSection>(HandlerName)!;

        foreach (var mastery in RestoreGroups(section.Pmc, groups, profile.CharacterData!.PmcData!.Skills))
        {
            context.ReportRestored(DisabledModdedContentCategory.Mastering, mastery.Id);
        }

        RestoreGroups(section.Scav, groups, profile.CharacterData.ScavData!.Skills);

        SaveOrRemoveSection(context, section, section.Pmc.Count == 0 && section.Scav.Count == 0);
    }

    private HashSet<string> GetGroupNames()
    {
        return globalTable.Configuration.Mastering.Select(group => group.Name).ToHashSet();
    }

    private static bool HasMissingGroup(Skills? skills, HashSet<string> groups)
    {
        return skills?.Mastering?.Any(mastery => !groups.Contains(mastery.Id)) ?? false;
    }

    private static List<MasterySkill> MoveMissingGroups(Skills? skills, HashSet<string> groups, List<MasterySkill> stored)
    {
        var missing = skills?.Mastering?.Where(mastery => !groups.Contains(mastery.Id)).ToList() ?? [];
        if (missing.Count > 0)
        {
            stored.AddRange(missing);
            skills!.Mastering = skills.Mastering!.Where(mastery => groups.Contains(mastery.Id)).ToList();
        }

        return missing;
    }

    private static List<MasterySkill> RestoreGroups(List<MasterySkill> stored, HashSet<string> groups, Skills? skills)
    {
        var returned = stored.Where(mastery => groups.Contains(mastery.Id)).ToList();
        if (skills is null || returned.Count == 0)
        {
            return [];
        }

        var mastering = skills.Mastering?.ToList() ?? [];
        foreach (var mastery in returned)
        {
            var existing = mastering.FirstOrDefault(current => current.Id == mastery.Id);
            if (existing is null)
            {
                mastering.Add(mastery);
            }
            else
            {
                existing.Progress = Math.Max(existing.Progress, mastery.Progress);
            }

            stored.Remove(mastery);
        }

        skills.Mastering = mastering;

        return returned;
    }
}
