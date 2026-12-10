using System.Text.Json.Nodes;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;

namespace SPTarkov.Server.Core.Migration.Migrations._5._0;

/// <summary>
///     Earlier 5.0 builds paired some quests with a flag of another loyalty tier, so finishing them opened that tier's
///     quests early. Clear the trader flags no completed quest of the profile owns and set the ones it does own.
/// </summary>
[Injectable]
public sealed class ClearUnearnedQuestFlags(QuestVariableHelper questVariableHelper, TemplateTable templateTable, JsonUtil jsonUtil)
    : AbstractProfileMigration
{
    public override string MigrationName
    {
        get { return "ClearUnearnedQuestFlags500"; }
    }

    public override bool CanMigrate(JsonObject profile, IEnumerable<IProfileMigration> previouslyRanMigrations)
    {
        if (
            !profile.TryGetObject(out var pmc, "characters", "pmc")
            || !pmc.TryGetArray(out var quests, "Quests")
            || !pmc.TryGetObject(out var variables, "Variables")
        )
        {
            return false;
        }

        // The check reads only the quest statuses and the flags
        var questData = new PmcData
        {
            Quests = jsonUtil.Deserialize<List<Models.Eft.Common.Tables.QuestStatus>>(quests.ToJsonString()),
            Variables = jsonUtil.Deserialize<Dictionary<MongoId, int>>(variables.ToJsonString()),
        };

        return UnearnedFlags(questData, profile["info"]?["edition"]?.GetValue<string>(), pmc["Info"]?["Side"]?.GetValue<string>()).Count
            > 0;
    }

    // The quest map needs the typed profile
    public override bool PostMigrate(SptProfile profile)
    {
        var pmc = profile.CharacterData?.PmcData;
        if (pmc?.Variables is not null)
        {
            Clear(pmc, profile.ProfileInfo?.Edition, pmc.Info?.Side);
        }

        return true;
    }

    /// <summary>
    ///     Remove the trader flags no completed quest owns, then set the flags the completed quests do own
    /// </summary>
    /// <param name="profile">Player profile</param>
    /// <param name="edition">Edition the profile was created with, e.g. "Standard"</param>
    /// <param name="side">Side of the character, e.g. "Bear"</param>
    public void Clear(PmcData profile, string? edition, string? side)
    {
        foreach (var flag in UnearnedFlags(profile, edition, side))
        {
            profile.Variables!.Remove(flag);
        }

        questVariableHelper.SyncAll(profile);
    }

    private List<MongoId> UnearnedFlags(PmcData profile, string? edition, string? side)
    {
        // A profile template can hand out flags with no quest done. The developer profile starts with all of them
        var template = edition is not null ? templateTable.Profiles.GetValueOrDefault(edition) : null;
        var given = (string.Equals(side, "bear", StringComparison.OrdinalIgnoreCase) ? template?.Bear : template?.Usec)
            ?.Character
            ?.Variables;

        return questVariableHelper.GetUnearnedMembers(profile).Where(flag => !(given?.ContainsKey(flag) ?? false)).ToList();
    }
}
