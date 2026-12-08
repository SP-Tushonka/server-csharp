using System.Text.Json.Nodes;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace SPTarkov.Server.Core.Migration.Migrations.Fixes;

[Injectable]
public sealed class InvalidPmcVoiceFix(TemplateTable templateTable, DefaultCustomisationHelper customisationHelper)
    : AbstractProfileMigration
{
    private const string BearSide = "Bear";
    private const string UsecSide = "Usec";

    public override string MigrationName
    {
        get { return "InvalidPmcVoiceFix"; }
    }

    public override bool CanMigrate(JsonObject profile, IEnumerable<IProfileMigration> previouslyRanMigrations)
    {
        return TryGetProfileCustomization(profile, out var side, out var customization)
            && (!customization.TryGetValue<string>(out var currentVoice, "Voice") || !IsValidVoice(currentVoice, side));
    }

    public override JsonObject? Migrate(JsonObject profile)
    {
        if (!TryGetProfileCustomization(profile, out var side, out var customization))
        {
            return base.Migrate(profile);
        }

        if (!customization.TryGetValue<string>(out var currentVoice, "Voice") || !IsValidVoice(currentVoice, side))
        {
            var defaultVoice = customisationHelper.GetDefaultVoice(side);
            if (defaultVoice is not null)
            {
                customization["Voice"] = defaultVoice.Id.ToString();
            }
        }

        return base.Migrate(profile);
    }

    private static bool TryGetProfileCustomization(JsonObject profile, out string side, out JsonObject customization)
    {
        side = "";
        customization = null!;

        return profile.TryGetValue<string>(out side, "characters", "pmc", "Info", "Side")
            && IsKnownSide(side)
            && profile.TryGetObject(out customization, "characters", "pmc", "Customization");
    }

    private bool IsValidVoice(string voiceId, string side)
    {
        if (!voiceId.TryParseMongoId(out var parsedVoiceId) || parsedVoiceId.IsEmpty)
        {
            return false;
        }

        // A voice that is not in the database belongs to a disabled mod. Its handler keeps it so it can come back with the mod
        return !templateTable.Customization.TryGetValue(parsedVoiceId, out var voice) || customisationHelper.IsVoiceForSide(voice, side);
    }

    private static bool IsKnownSide(string side)
    {
        return side.Equals(BearSide, StringComparison.OrdinalIgnoreCase) || side.Equals(UsecSide, StringComparison.OrdinalIgnoreCase);
    }
}
