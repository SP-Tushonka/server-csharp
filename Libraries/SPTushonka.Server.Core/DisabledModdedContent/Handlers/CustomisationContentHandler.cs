using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Spt.Tables;
using Customization = SPTarkov.Server.Core.Models.Eft.Common.Tables.Customization;

namespace SPTarkov.Server.Core.DisabledModdedContent.Handlers;

[Injectable]
public sealed class CustomisationContentHandler(
    TemplateTable templateTable,
    ProfileHelper profileHelper,
    DefaultCustomisationHelper customisationHelper
) : AbstractDisabledModdedContentHandler
{
    public const string SectionName = "customisation";

    public override string HandlerName
    {
        get { return SectionName; }
    }

    public override bool CanStore(SptProfile profile, DisabledModdedContentContext context)
    {
        var pmcData = profile.CharacterData!.PmcData!;

        return (profile.CustomisationUnlocks?.Any(unlock => IsMissing(unlock.Id)) ?? false)
            || GetWornParts(pmcData.Customization).Any(part => IsMissing(part.Value))
            || (pmcData.Hideout?.Customization?.Values.Any(IsMissing) ?? false)
            || (pmcData.Hideout?.MannequinPoses?.Values.Any(IsMissing) ?? false);
    }

    public override void Store(SptProfile profile, DisabledModdedContentContext context)
    {
        var pmcData = profile.CharacterData!.PmcData!;
        var section = context.GetSection<DisabledCustomisationSection>(HandlerName) ?? new DisabledCustomisationSection();

        foreach (var unlock in profile.CustomisationUnlocks?.Where(unlock => IsMissing(unlock.Id)).ToList() ?? [])
        {
            section.Unlocks.Add(unlock);
            profile.CustomisationUnlocks!.Remove(unlock);
            context.ReportStored(DisabledModdedContentCategory.Customisation, $"unlock {unlock.Id}");
        }

        var side = pmcData.Info?.Side ?? string.Empty;
        // An edition added by a disabled mod has no template, and the standard one still gives sensible defaults
        var template = (
            profileHelper.GetProfileTemplateForSide(profile.ProfileInfo?.Edition ?? string.Empty, side)
            ?? profileHelper.GetProfileTemplateForSide("Standard", side)
        )?.Character;
        var defaultParts = GetWornParts(template?.Customization);

        // Profile templates leave the head and voice blank because the player picks them when creating a character
        AddPart(defaultParts, nameof(Customization.Head), customisationHelper.GetDefaultHead(side)?.Id);
        AddPart(defaultParts, nameof(Customization.Voice), customisationHelper.GetDefaultVoice(side)?.Id);

        // A newer missing choice replaces an older one in the section because it is what the player picked last
        foreach (var part in GetWornParts(pmcData.Customization).Where(part => IsMissing(part.Value)))
        {
            MongoId? replacement = defaultParts.TryGetValue(part.Key, out var defaultPart) ? defaultPart : null;
            section.Worn[part.Key] = new DisabledCustomisationChoice { Original = part.Value, ReplacedWith = replacement };
            SetWornPart(pmcData.Customization!, part.Key, replacement);
            context.ReportStored(DisabledModdedContentCategory.Customisation, $"{part.Key} {part.Value}");
        }

        var hideoutCustomisation = pmcData.Hideout?.Customization;
        foreach (var (customisationType, customisationId) in hideoutCustomisation?.Where(entry => IsMissing(entry.Value)).ToList() ?? [])
        {
            MongoId? replacement =
                template?.Hideout?.Customization?.TryGetValue(customisationType, out var defaultId) == true ? defaultId : null;
            section.Hideout[customisationType] = new DisabledCustomisationChoice { Original = customisationId, ReplacedWith = replacement };

            if (replacement is null)
            {
                hideoutCustomisation!.Remove(customisationType);
            }
            else
            {
                hideoutCustomisation![customisationType] = replacement.Value;
            }

            context.ReportStored(DisabledModdedContentCategory.Customisation, $"hideout {customisationType} {customisationId}");
        }

        var poses = pmcData.Hideout?.MannequinPoses;
        foreach (var (mannequinId, poseId) in poses?.Where(entry => IsMissing(entry.Value)).ToList() ?? [])
        {
            section.MannequinPoses[mannequinId] = poseId;
            poses!.Remove(mannequinId);
            context.ReportStored(DisabledModdedContentCategory.Customisation, $"mannequin pose {poseId}");
        }

        SaveSection(section, context);
    }

    public override void Restore(SptProfile profile, DisabledModdedContentContext context)
    {
        var pmcData = profile.CharacterData!.PmcData!;
        var section = context.GetSection<DisabledCustomisationSection>(HandlerName)!;

        foreach (var unlock in section.Unlocks.Where(unlock => !IsMissing(unlock.Id)).ToList())
        {
            profile.CustomisationUnlocks ??= [];
            profile.CustomisationUnlocks.Add(unlock);
            section.Unlocks.Remove(unlock);
            context.ReportRestored(DisabledModdedContentCategory.Customisation, $"unlock {unlock.Id}");
        }

        // Only put a choice back if the player is still using its replacement. Anything else is a newer choice of theirs
        foreach (var (part, choice) in section.Worn.Where(part => !IsMissing(part.Value.Original)).ToList())
        {
            MongoId? current = GetWornParts(pmcData.Customization).TryGetValue(part, out var wornPart) ? wornPart : null;
            if (current == choice.ReplacedWith)
            {
                SetWornPart(pmcData.Customization!, part, choice.Original);
                context.ReportRestored(DisabledModdedContentCategory.Customisation, $"{part} {choice.Original}");
            }

            section.Worn.Remove(part);
        }

        var hideoutCustomisation = pmcData.Hideout?.Customization;
        foreach (var (customisationType, choice) in section.Hideout.Where(entry => !IsMissing(entry.Value.Original)).ToList())
        {
            MongoId? current = hideoutCustomisation?.TryGetValue(customisationType, out var currentId) == true ? currentId : null;
            if (hideoutCustomisation is not null && current == choice.ReplacedWith)
            {
                hideoutCustomisation[customisationType] = choice.Original;
                context.ReportRestored(DisabledModdedContentCategory.Customisation, $"hideout {customisationType} {choice.Original}");
            }

            section.Hideout.Remove(customisationType);
        }

        foreach (var (mannequinId, poseId) in section.MannequinPoses.Where(entry => !IsMissing(entry.Value)).ToList())
        {
            if (pmcData.Hideout is not null)
            {
                pmcData.Hideout.MannequinPoses ??= [];
                if (pmcData.Hideout.MannequinPoses.TryAdd(mannequinId, poseId))
                {
                    context.ReportRestored(DisabledModdedContentCategory.Customisation, $"mannequin pose {poseId}");
                }
            }

            section.MannequinPoses.Remove(mannequinId);
        }

        SaveSection(section, context);
    }

    private bool IsMissing(MongoId customisationId)
    {
        return !templateTable.Customization.ContainsKey(customisationId);
    }

    private static Dictionary<string, MongoId> GetWornParts(Customization? customization)
    {
        var parts = new Dictionary<string, MongoId>();
        AddPart(parts, nameof(Customization.Head), customization?.Head);
        AddPart(parts, nameof(Customization.Voice), customization?.Voice);
        AddPart(parts, nameof(Customization.Body), customization?.Body);
        AddPart(parts, nameof(Customization.Feet), customization?.Feet);
        AddPart(parts, nameof(Customization.Hands), customization?.Hands);
        AddPart(parts, nameof(Customization.DogTag), customization?.DogTag);

        return parts;
    }

    private static void AddPart(Dictionary<string, MongoId> parts, string name, MongoId? customisationId)
    {
        if (customisationId is not null)
        {
            parts[name] = customisationId.Value;
        }
    }

    private static void SetWornPart(Customization customization, string part, MongoId? customisationId)
    {
        switch (part)
        {
            case nameof(Customization.Head):
                customization.Head = customisationId;
                break;
            case nameof(Customization.Voice):
                customization.Voice = customisationId;
                break;
            case nameof(Customization.Body):
                customization.Body = customisationId;
                break;
            case nameof(Customization.Feet):
                customization.Feet = customisationId;
                break;
            case nameof(Customization.Hands):
                customization.Hands = customisationId;
                break;
            case nameof(Customization.DogTag):
                customization.DogTag = customisationId;
                break;
        }
    }

    private void SaveSection(DisabledCustomisationSection section, DisabledModdedContentContext context)
    {
        SaveOrRemoveSection(
            context,
            section,
            section.Unlocks.Count == 0 && section.Worn.Count == 0 && section.Hideout.Count == 0 && section.MannequinPoses.Count == 0
        );
    }
}
