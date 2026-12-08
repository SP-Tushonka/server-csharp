using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.DisabledModdedContent;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils;

namespace SPTarkov.Server.Core.Services.Profile;

/// <summary>
///     Runs the disabled modded content handlers against every profile.
///     Runs last because mods are free to add quests and customisation after profiles load
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class DisabledModdedContentService(
    IEnumerable<IDisabledModdedContentHandler> handlers,
    DisabledModdedItemHelper itemHelper,
    SaveServer saveServer,
    MailSendService mailSendService,
    TimeUtil timeUtil,
    CoreConfig coreConfig,
    ServerLocalisationService serverLocalisationService,
    ISptLogger<DisabledModdedContentService> logger
) : IOnLoad
{
    private readonly List<IDisabledModdedContentHandler> _sortedHandlers = handlers.SortByPrerequisites(handler =>
        handler.PrerequisiteHandlers
    );

    /// <summary>
    ///     True once startup has processed every profile. Profiles loaded after that are processed as they load
    /// </summary>
    public bool HasProcessedStartupProfiles { get; private set; }

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        foreach (var (sessionId, profile) in saveServer.GetProfiles())
        {
            ProcessProfile(sessionId, profile);
        }

        HasProcessedStartupProfiles = true;

        return Task.CompletedTask;
    }

    /// <summary>
    ///     Store what is missing from a profile and restore what has returned
    /// </summary>
    /// <param name="sessionId">Profile id</param>
    /// <param name="profile">Profile to process</param>
    public void ProcessProfile(MongoId sessionId, SptProfile profile)
    {
        if (!IsProfilePlayable(sessionId, profile))
        {
            return;
        }

        var context = new DisabledModdedContentContext(profile, timeUtil.GetTimeStamp(), itemHelper.IsItemMissing);

        try
        {
            foreach (var handler in _sortedHandlers.Where(handler => handler.CanStore(profile, context)))
            {
                handler.Store(profile, context);
            }

            RestoreReturnedContent(profile, context);

            // Purging after restoring only gives up on content whose mod is still missing.
            // The second restore places what the purge handed back
            if (coreConfig.Fixes.PurgeDisabledModdedContent)
            {
                PurgeStoredContent(profile, context);
                RestoreReturnedContent(profile, context);
            }
        }
        catch (Exception ex)
        {
            // An invalid profile is never saved, so a handler failing halfway cannot damage the file
            logger.Critical($"Failed to process disabled modded content for profile: {sessionId}. The profile will be marked as invalid.");
            logger.Critical(ex.ToString());
            profile.ProfileInfo!.InvalidOrUnloadableProfile = true;

            return;
        }

        context.SaveTo(profile);
        NotifyPlayer(sessionId, context);
    }

    private void RestoreReturnedContent(SptProfile profile, DisabledModdedContentContext context)
    {
        foreach (var handler in _sortedHandlers.Where(handler => handler.CanRestore(profile, context)))
        {
            handler.Restore(profile, context);
        }
    }

    private void PurgeStoredContent(SptProfile profile, DisabledModdedContentContext context)
    {
        foreach (var handler in _sortedHandlers)
        {
            handler.Purge(profile, context);
        }

        itemHelper.PurgeMissingItems(context);
        context.Purged = true;
    }

    private void NotifyPlayer(MongoId sessionId, DisabledModdedContentContext context)
    {
        if (context.Stored.Count == 0 && context.Restored.Count == 0 && context.Removed.Count == 0 && context.Moved.Count == 0)
        {
            return;
        }

        LogReports(sessionId, "stored", context.Stored);
        LogReports(sessionId, "restored", context.Restored);
        LogReports(sessionId, "removed", context.Removed);
        LogReports(sessionId, "moved", context.Moved);

        var lines = new List<string>();
        if (context.Stored.Count > 0 || context.Removed.Count > 0)
        {
            lines.Add(serverLocalisationService.GetText("disabled_modded_content-intro"));
        }

        AddSummaryLine(lines, "disabled_modded_content-stored", context.Stored);
        AddSummaryLine(lines, "disabled_modded_content-restored", context.Restored);
        AddSummaryLine(lines, "disabled_modded_content-removed", context.Removed);
        AddSummaryLine(lines, "disabled_modded_content-moved", context.Moved);

        if (context.MovedToFreeSpaceCount > 0)
        {
            lines.Add(serverLocalisationService.GetText("disabled_modded_content-free_space"));
        }

        mailSendService.SendSystemMessageToPlayer(sessionId, string.Join("\n", lines), null);
    }

    private void LogReports(MongoId sessionId, string action, Dictionary<string, List<string>> reports)
    {
        foreach (var (category, details) in reports)
        {
            logger.Warning($"Profile {sessionId} {action} {details.Count} {category}: {string.Join(", ", details)}");
        }
    }

    private void AddSummaryLine(List<string> lines, string localeKey, Dictionary<string, List<string>> reports)
    {
        if (reports.Count == 0)
        {
            return;
        }

        var list = string.Join(", ", reports.Select(report => $"{GetCategoryName(report.Key)}: {report.Value.Count}").Order());
        lines.Add(serverLocalisationService.GetText(localeKey, new { list }));
    }

    private string GetCategoryName(string category)
    {
        // A category a mod reports without its own locale key comes back as the key itself
        var key = $"disabled_modded_content-category-{category}";
        var name = serverLocalisationService.GetText(key);

        return name == key ? category : name;
    }

    private bool IsProfilePlayable(MongoId sessionId, SptProfile profile)
    {
        return !saveServer.IsProfileInvalidOrUnloadable(sessionId)
            && profile.ProfileInfo?.IsWiped != true
            && profile.CharacterData?.PmcData?.Info is not null
            && profile.CharacterData.ScavData?.Info is not null;
    }
}
