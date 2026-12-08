using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Eft.Profile;

namespace SPTarkov.Server.Core.DisabledModdedContent.Handlers;

[Injectable]
public sealed class UserBuildContentHandler(DisabledModdedItemHelper itemHelper) : AbstractDisabledModdedContentHandler
{
    public override string HandlerName
    {
        get { return "userBuilds"; }
    }

    public override bool CanStore(SptProfile profile, DisabledModdedContentContext context)
    {
        var builds = profile.UserBuildData;

        return (builds?.WeaponBuilds?.Any(IsMissing) ?? false)
            || (builds?.EquipmentBuilds?.Any(IsMissing) ?? false)
            || (builds?.MagazineBuilds?.Any(IsMissing) ?? false);
    }

    public override void Store(SptProfile profile, DisabledModdedContentContext context)
    {
        var builds = profile.UserBuildData!;
        var section = context.GetSection<DisabledBuildSection>(HandlerName) ?? new DisabledBuildSection();

        var moved = MoveBuilds(builds.WeaponBuilds, section.Weapon, IsMissing)
            .Concat<UserBuild>(MoveBuilds(builds.EquipmentBuilds, section.Equipment, IsMissing))
            .Concat(MoveBuilds(builds.MagazineBuilds, section.Magazine, IsMissing));
        foreach (var build in moved)
        {
            context.ReportStored(DisabledModdedContentCategory.Builds, build.Name ?? build.Id.ToString());
        }

        SaveSection(section, context);
    }

    public override void Restore(SptProfile profile, DisabledModdedContentContext context)
    {
        profile.UserBuildData ??= new UserBuilds();
        var builds = profile.UserBuildData;
        builds.WeaponBuilds ??= [];
        builds.EquipmentBuilds ??= [];
        builds.MagazineBuilds ??= [];
        var section = context.GetSection<DisabledBuildSection>(HandlerName)!;

        var moved = MoveBuilds(section.Weapon, builds.WeaponBuilds, build => !IsMissing(build))
            .Concat<UserBuild>(MoveBuilds(section.Equipment, builds.EquipmentBuilds, build => !IsMissing(build)))
            .Concat(MoveBuilds(section.Magazine, builds.MagazineBuilds, build => !IsMissing(build)));
        foreach (var build in moved)
        {
            context.ReportRestored(DisabledModdedContentCategory.Builds, build.Name ?? build.Id.ToString());
        }

        SaveSection(section, context);
    }

    private bool IsMissing(WeaponBuild build)
    {
        return itemHelper.HasMissingItem(build.Items);
    }

    private bool IsMissing(EquipmentBuild build)
    {
        return itemHelper.HasMissingItem(build.Items);
    }

    private bool IsMissing(MagazineBuild build)
    {
        // Magazine builds keep a null entry for every empty cartridge position
        return build.Items?.Any(item => item is not null && itemHelper.IsItemMissing(item.TemplateId)) ?? false;
    }

    private static List<T> MoveBuilds<T>(List<T>? source, List<T> target, Func<T, bool> shouldMove)
        where T : UserBuild
    {
        var buildsToMove = source?.Where(shouldMove).ToList() ?? [];
        foreach (var build in buildsToMove)
        {
            target.Add(build);
            source!.Remove(build);
        }

        return buildsToMove;
    }

    private void SaveSection(DisabledBuildSection section, DisabledModdedContentContext context)
    {
        SaveOrRemoveSection(context, section, section.Weapon.Count == 0 && section.Equipment.Count == 0 && section.Magazine.Count == 0);
    }
}
