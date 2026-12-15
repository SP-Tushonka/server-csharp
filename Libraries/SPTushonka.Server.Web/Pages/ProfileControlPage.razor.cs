using System.Text.Json;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Web.Models.Profiles;
using SPTarkov.Server.Web.Services;

namespace SPTarkov.Server.Web.Pages;

public partial class ProfileControlPage : IDisposable
{
    private const int OverviewTab = 0;
    private static readonly TimeSpan PresenceInterval = TimeSpan.FromSeconds(5);

    // The numbers are the cases of the content switch on the page
    private static readonly IReadOnlyList<ProfileTab> Tabs =
    [
        new(0, "profiles-tab-overview"),
        new(1, "profiles-tab-character"),
        new(2, "profiles-tab-skills"),
        new(3, "profiles-tab-hideout"),
        new(4, "profiles-tab-quests"),
        new(8, "profiles-tab-story"),
        new(5, "profiles-tab-traders"),
        new(7, "profiles-tab-give"),
        new(6, "profiles-tab-prestige"),
    ];

    private bool _actionsOpen;

    [SupplyParameterFromQuery(Name = "id")]
    private string? IdQuery { get; set; }

    private readonly List<ProfileSummary> _profiles = [];
    private readonly List<string> _editions = [];
    private HashSet<string> _onlineIds = [];
    private HashSet<string> _inRaidIds = [];
    private readonly CancellationTokenSource _presenceWatch = new();
    private string? _selectedId;
    private ProfileDetails? _details;
    private ProfileEditModel? _original;
    private ProfileEditModel? _edit;
    private string? _originalSnapshot;
    private string? _deleteConfirmation;
    private int _tab;
    private bool _isBusy;

    [Inject]
    private SaveServer SaveServer { get; set; } = null!;

    [Inject]
    private ProfileHelper ProfileHelper { get; set; } = null!;

    [Inject]
    private TemplateTable TemplateTable { get; set; } = null!;

    [Inject]
    private HashUtil HashUtil { get; set; } = null!;

    [Inject]
    private ProfileEditorService ProfileEditorService { get; set; } = null!;

    [Inject]
    private ProfileOverviewBuilder ProfileOverviewBuilder { get; set; } = null!;

    [Inject]
    private IDialogService DialogService { get; set; } = null!;

    [Inject]
    private ISnackbar Snackbar { get; set; } = null!;

    [Inject]
    private WebLocalizationService WebLocalizationService { get; set; } = null!;

    private ProfileSummary? SelectedProfile
    {
        get { return _profiles.FirstOrDefault(profile => profile.Id == _selectedId); }
    }

    private bool IsSelectedOnline
    {
        get { return _selectedId is not null && _onlineIds.Contains(_selectedId); }
    }

    private bool IsSelectedInRaid
    {
        get { return _selectedId is not null && _inRaidIds.Contains(_selectedId); }
    }

    // Wiped and account only profiles have no character until the game creates one
    private bool CanEdit
    {
        get
        {
            var profile = SelectedProfile;
            return profile is not null && profile.HasCharacter && !profile.IsWiped && !profile.IsInvalid;
        }
    }

    private bool IsDirty
    {
        get { return _edit is not null && JsonSerializer.Serialize(_edit) != _originalSnapshot; }
    }

    protected override void OnInitialized()
    {
        _editions.AddRange(TemplateTable.Profiles.Keys.Order());
        RefreshProfiles();

        // The Status page links to a profile by its id
        var initial = _profiles.FirstOrDefault(profile => profile.Id == IdQuery) ?? _profiles.FirstOrDefault();
        if (initial is not null)
        {
            _selectedId = initial.Id;
            LoadSelected();
        }

        _ = WatchPresenceAsync();
    }

    public void Dispose()
    {
        _presenceWatch.Cancel();
        _presenceWatch.Dispose();
    }

    // Players join and leave without the page knowing, so the online and in raid badges are polled
    private async Task WatchPresenceAsync()
    {
        using var timer = new PeriodicTimer(PresenceInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(_presenceWatch.Token))
            {
                var online = _onlineIds;
                var inRaid = _inRaidIds;
                RefreshPresence();

                if (!online.SetEquals(_onlineIds) || !inRaid.SetEquals(_inRaidIds))
                {
                    await InvokeAsync(StateHasChanged);
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private void RefreshPresence()
    {
        _onlineIds = _profiles
            .Where(profile => ProfileEditorService.IsOnline(new MongoId(profile.Id)))
            .Select(profile => profile.Id)
            .ToHashSet();
        _inRaidIds = _profiles
            .Where(profile => ProfileEditorService.IsInRaid(new MongoId(profile.Id)))
            .Select(profile => profile.Id)
            .ToHashSet();
    }

    private void RefreshProfiles()
    {
        _profiles.Clear();
        _profiles.AddRange(
            SaveServer
                .GetProfiles()
                .OrderBy(profile => profile.Value.ProfileInfo?.Username, StringComparer.OrdinalIgnoreCase)
                .Select(profile => ProfileOverviewBuilder.BuildSummary(profile.Key, profile.Value))
        );
        RefreshPresence();

        if (_selectedId is not null && SelectedProfile is null)
        {
            ClearSelection();
        }
    }

    private async Task SelectProfile(ProfileSummary profile)
    {
        if (profile.Id == _selectedId || !await ConfirmDiscardAsync())
        {
            return;
        }

        _selectedId = profile.Id;
        _deleteConfirmation = null;
        LoadSelected();
    }

    private void LoadSelected()
    {
        var summary = SelectedProfile;
        if (summary is null)
        {
            ClearSelection();
            return;
        }

        var profileId = new MongoId(summary.Id);
        _details = ProfileOverviewBuilder.BuildDetails(summary, SaveServer.GetProfile(profileId));

        if (CanEdit)
        {
            _original = ProfileEditorService.BuildEditModel(profileId);
            _edit = _original.Clone();
            _originalSnapshot = JsonSerializer.Serialize(_original);
        }
        else
        {
            _original = null;
            _edit = null;
            _originalSnapshot = null;
            _tab = OverviewTab;
        }
    }

    private void ClearSelection()
    {
        _selectedId = null;
        _details = null;
        _original = null;
        _edit = null;
        _originalSnapshot = null;
        _tab = OverviewTab;
    }

    private async Task CreateProfile(ProfileCreateRequest request)
    {
        if (!TemplateTable.Profiles.ContainsKey(request.Edition))
        {
            Snackbar.Add(L("profiles-valid-edition-required"), Severity.Warning);
            return;
        }

        if (
            SaveServer
                .GetProfiles()
                .Values.Any(profile => string.Equals(profile.ProfileInfo?.Username, request.Username, StringComparison.OrdinalIgnoreCase))
        )
        {
            Snackbar.Add(L("profiles-username-exists"), Severity.Warning);
            return;
        }

        await RunAsync(async () =>
        {
            var profileId = new MongoId();
            SaveServer.CreateProfile(
                new Info
                {
                    ProfileId = profileId,
                    ScavengerId = new MongoId(),
                    Aid = HashUtil.GenerateAccountId(),
                    Username = request.Username,
                    IsWiped = true,
                    Edition = request.Edition,
                }
            );
            await SaveServer.LoadProfileAsync(profileId);
            await SaveServer.SaveProfileAsync(profileId);

            RefreshProfiles();
            _selectedId = profileId.ToString();
            LoadSelected();
            Snackbar.Add(L("profiles-created"), Severity.Success);
        });
    }

    private void RefreshAfterStoryChange()
    {
        RefreshProfiles();
        LoadSelected();
    }

    private async Task SaveEdits()
    {
        if (_edit is null || _original is null)
        {
            return;
        }

        var errors = ProfileEditorService.Validate(_edit);
        if (errors.Count > 0)
        {
            foreach (var error in errors)
            {
                Snackbar.Add(Format(error), Severity.Warning);
            }

            return;
        }

        if (
            IsSelectedInRaid
            && !await ConfirmAsync("profiles-in-raid-save-title", L("profiles-in-raid-save-message"), "profiles-save-changes")
        )
        {
            return;
        }

        var original = _original;
        var edit = _edit;

        await RunAsync(async () =>
        {
            var notes = await ProfileEditorService.SaveEditsAsync(original, edit);

            Snackbar.Add(string.Format(L("profiles-edits-saved"), edit.Username.Trim()), Severity.Success);
            foreach (var note in notes)
            {
                Snackbar.Add(Format(note), Severity.Info);
            }

            RefreshProfiles();
            LoadSelected();
        });
    }

    private void DiscardEdits()
    {
        if (_original is not null)
        {
            _edit = _original.Clone();
        }
    }

    private async Task GrantPrestige(ProfilePrestigeGrantRequest request)
    {
        if (
            request.FullWipe
            && !await ConfirmAsync("profiles-prestige-wipe-title", L("profiles-prestige-wipe-message"), "profiles-add-prestige")
        )
        {
            return;
        }

        await RunAsync(async () =>
        {
            await ProfileEditorService.GrantPrestigeAsync(new MongoId(request.ProfileId), request.TargetLevel, request.FullWipe);
            Snackbar.Add(string.Format(L("profiles-prestige-granted"), request.TargetLevel), Severity.Success);
            RefreshProfiles();
            LoadSelected();
        });
    }

    private async Task SaveToDisk()
    {
        var profile = SelectedProfile;
        if (profile is null)
        {
            return;
        }

        await RunAsync(async () =>
        {
            await SaveServer.SaveProfileAsync(new MongoId(profile.Id));
            Snackbar.Add(string.Format(L("profiles-saved"), profile.Username), Severity.Success);
        });
    }

    private async Task ReloadFromDisk()
    {
        var profile = SelectedProfile;
        if (profile is null || !await ConfirmAsync("profiles-reload-title", L("profiles-reload-message"), "profiles-action-reload"))
        {
            return;
        }

        await RunAsync(async () =>
        {
            await SaveServer.LoadProfileAsync(new MongoId(profile.Id));
            RefreshProfiles();
            LoadSelected();
            Snackbar.Add(string.Format(L("profiles-reloaded"), profile.Username), Severity.Info);
        });
    }

    private async Task ClearMessages()
    {
        var profile = SelectedProfile;
        if (
            profile is null
            || !await ConfirmAsync(
                "profiles-clear-messages-title",
                string.Format(L("profiles-clear-messages-message"), profile.Username),
                "profiles-action-clear-messages"
            )
        )
        {
            return;
        }

        await RunAsync(async () =>
        {
            var result = ProfileHelper.RemoveAllDialoguesFromProfile(profile.Id);
            if (!result.Cleared)
            {
                Snackbar.Add(string.Format(L("profiles-no-messages"), profile.Username), Severity.Warning);
                return;
            }

            await SaveServer.SaveProfileAsync(new MongoId(profile.Id));
            Snackbar.Add(string.Format(L("profiles-clear-messages"), profile.Username, result.Count), Severity.Success);
        });
    }

    private async Task DeleteProfile()
    {
        var profile = SelectedProfile;
        if (profile is null || _deleteConfirmation?.Trim() != profile.Username)
        {
            return;
        }

        await RunAsync(() =>
        {
            var deleted = SaveServer.RemoveProfile(new MongoId(profile.Id));
            Snackbar.Add(
                string.Format(deleted ? L("profiles-deleted") : L("profiles-delete-failed"), profile.Username),
                deleted ? Severity.Success : Severity.Error
            );
            ClearSelection();
            RefreshProfiles();
            return Task.CompletedTask;
        });
    }

    private async Task RunAsync(Func<Task> action)
    {
        _isBusy = true;

        try
        {
            await action();
        }
        catch (Exception exception)
        {
            Snackbar.Add(exception.InnerException?.Message ?? exception.Message, Severity.Error);
        }
        finally
        {
            _isBusy = false;
        }
    }

    private async Task<bool> ConfirmDiscardAsync()
    {
        return !IsDirty || await ConfirmAsync("profiles-discard-title", L("profiles-discard-message"), "profiles-discard");
    }

    private async Task<bool> ConfirmAsync(string titleKey, string message, string yesKey)
    {
        return await DialogService.ShowMessageBoxAsync(L(titleKey), message, yesText: L(yesKey), cancelText: L("presets-cancel")) == true;
    }

    private IEnumerable<string> GetMetaParts(ProfileSummary profile)
    {
        yield return string.Format(L("profiles-meta-account"), profile.Username);

        if (profile.HasCharacter)
        {
            yield return profile.Side;
        }

        yield return profile.Edition;
        yield return profile.Status;
    }

    private string SaveBarText
    {
        get
        {
            if (IsDirty)
            {
                return L("profiles-unsaved-changes");
            }

            if (IsSelectedInRaid)
            {
                return L("profiles-savebar-in-raid");
            }

            return IsSelectedOnline ? L("profiles-savebar-online") : L("profiles-savebar-clean");
        }
    }

    private static string FormatNumber(double? value)
    {
        return value is null ? "0" : value.Value.ToString("N0");
    }

    private async Task RunMenuAction(Func<Task> action)
    {
        _actionsOpen = false;
        await action();
    }

    private string Format(ProfileEditMessage message)
    {
        return string.Format(L(message.Key), message.Args);
    }

    private string L(string key)
    {
        return WebLocalizationService.GetText(key);
    }

    private sealed record ProfileTab(int Index, string LabelKey);
}
