using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace SPTarkov.Server.Core.Helpers.Profile;

[Injectable]
public class DefaultCustomisationHelper(TemplateTable templateTable, GlobalTable globalTable)
{
    private const string UsecSide = "Usec";
    private const string HeadBodyPart = "Head";
    private const string VoiceParentId = "5fc100cf95572123ae738483";

    /// <summary>
    ///     Check whether a customisation is a head usable by a side
    /// </summary>
    /// <param name="customisation">Customisation to check</param>
    /// <param name="side">Bear or Usec</param>
    /// <returns>True when a player of that side can wear it</returns>
    public bool IsHeadForSide(CustomizationItem customisation, string side)
    {
        return customisation.Properties.BodyPart == HeadBodyPart && HasSide(customisation.Properties.Side, side);
    }

    /// <summary>
    ///     Check whether a customisation is a voice usable by a side
    /// </summary>
    /// <param name="customisation">Customisation to check</param>
    /// <param name="side">Bear or Usec</param>
    /// <returns>True when a player of that side can use it</returns>
    public bool IsVoiceForSide(CustomizationItem customisation, string side)
    {
        return customisation.Parent == VoiceParentId && HasSide(customisation.Properties.Side, side);
    }

    /// <summary>
    ///     Get the default head of a side
    /// </summary>
    /// <param name="side">Bear or Usec</param>
    /// <returns>Default head, null when the database has none</returns>
    public CustomizationItem? GetDefaultHead(string side)
    {
        var defaultHeadName = side.Equals(UsecSide, StringComparison.OrdinalIgnoreCase) ? "DefaultUsecHead" : "DefaultBearHead";

        return templateTable.Customization.Values.FirstOrDefault(customisation =>
            customisation.Name == defaultHeadName && IsHeadForSide(customisation, side)
        );
    }

    /// <summary>
    ///     Get the default voice of a side
    /// </summary>
    /// <param name="side">Bear or Usec</param>
    /// <returns>Default voice, null when the database has none</returns>
    public CustomizationItem? GetDefaultVoice(string side)
    {
        var defaultVoiceName = globalTable
            .Configuration.Customization.VoiceOptions.FirstOrDefault(voiceOption => HasSide(voiceOption.Side, side))
            ?.Voice;

        if (defaultVoiceName is null)
        {
            return null;
        }

        return templateTable.Customization.Values.FirstOrDefault(customisation =>
                customisation.Properties.Name == defaultVoiceName && IsVoiceForSide(customisation, side)
            )
            ?? templateTable.Customization.Values.FirstOrDefault(customisation =>
                IsVoiceForSide(customisation, side) && customisation.Properties.AvailableAsDefault
            );
    }

    private static bool HasSide(IEnumerable<string>? sides, string side)
    {
        return sides?.Any(value => value.Equals(side, StringComparison.OrdinalIgnoreCase)) ?? false;
    }
}
