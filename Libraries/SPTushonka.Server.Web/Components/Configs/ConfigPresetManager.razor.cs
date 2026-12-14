using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using MudBlazor;
using SPTarkov.Server.Core.Loaders;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Web.Models.Configs;

namespace SPTarkov.Server.Web.Components.Configs;

public partial class ConfigPresetManager
{
    // Legacy presets hold a snapshot of every config, about 1.5 MB
    private const long MaxImportBytes = 20 * 1024 * 1024;
    private const int PreviewEntryCount = 3;

    private readonly Dictionary<string, IReadOnlyList<ConfigPresetEntry>> _entriesByPresetId = [];
    private readonly HashSet<string> _expanded = [];
    private PresetFilter _filter = PresetFilter.All;
    private string? _renamingId;
    private string? _renameText;
    private string? _createName;
    private bool _creating;
    private bool _isBusy;

    /// <summary>
    ///     Open the editor on a preset. An empty config id keeps the config the editor shows
    /// </summary>
    [Parameter]
    public EventCallback<ConfigPresetEditRequest> OnOpenInEditor { get; set; }

    /// <summary>
    ///     Raised after any change that can alter runtime configs or the preset list
    /// </summary>
    [Parameter]
    public EventCallback OnPresetsChanged { get; set; }

    private IReadOnlyList<ConfigPreset> AllPresets
    {
        get { return ConfigEditorService.GetPresets(); }
    }

    // Presets are stored with the highest priority last
    private IReadOnlyList<ConfigPreset> ActivePresets
    {
        get
        {
            return ConfigEditorService.GetActivePresetIds().Reverse().Select(ConfigEditorService.GetPreset).OfType<ConfigPreset>().ToList();
        }
    }

    private IReadOnlyList<ConfigPreset> ShownPresets
    {
        get
        {
            var active = ActivePresets;
            var inactive = AllPresets.Where(preset => !ConfigEditorService.IsPresetActive(preset.Id));

            return _filter switch
            {
                PresetFilter.On => active,
                PresetFilter.Off => inactive.ToList(),
                _ => active.Concat(inactive).ToList(),
            };
        }
    }

    protected override async Task OnInitializedAsync()
    {
        await LoadEntriesAsync();
    }

    private async Task LoadEntriesAsync()
    {
        _entriesByPresetId.Clear();

        foreach (var preset in AllPresets)
        {
            _entriesByPresetId[preset.Id] = await ConfigEditorService.GetPresetEntriesAsync(preset.Id);
        }
    }

    private IReadOnlyList<ConfigPresetEntry> GetEntries(string presetId)
    {
        return _entriesByPresetId.GetValueOrDefault(presetId) ?? [];
    }

    private int GetPriority(string presetId)
    {
        return ActivePresets.Select(preset => preset.Id).ToList().IndexOf(presetId) + 1;
    }

    private void ToggleExpanded(string presetId)
    {
        if (!_expanded.Remove(presetId))
        {
            _expanded.Add(presetId);
        }
    }

    private void StartCreate()
    {
        _creating = true;
        _createName = null;
    }

    private async Task OnCreateKeyUp(KeyboardEventArgs args)
    {
        if (args.Key == "Enter")
        {
            await CreatePreset();
        }
        else if (args.Key == "Escape")
        {
            _creating = false;
        }
    }

    private async Task CreatePreset()
    {
        if (_isBusy || string.IsNullOrWhiteSpace(_createName))
        {
            return;
        }

        ConfigPreset? created = null;
        var name = _createName;

        await RunAsync(async () => created = await ConfigEditorService.CreatePresetAsync(name), null);

        if (created is not null)
        {
            _creating = false;
            await OnOpenInEditor.InvokeAsync(new ConfigPresetEditRequest(created.Id, string.Empty));
        }
    }

    private void StartRename(ConfigPreset preset)
    {
        _renamingId = preset.Id;
        _renameText = preset.Name;
    }

    private bool CanRename(ConfigPreset preset)
    {
        return !string.IsNullOrWhiteSpace(_renameText) && !string.Equals(_renameText.Trim(), preset.Name, StringComparison.Ordinal);
    }

    private async Task OnRenameKeyUp(KeyboardEventArgs args, string presetId)
    {
        if (args.Key == "Enter")
        {
            await RenamePreset(presetId);
        }
        else if (args.Key == "Escape")
        {
            _renamingId = null;
        }
    }

    private async Task RenamePreset(string presetId)
    {
        var preset = ConfigEditorService.GetPreset(presetId);

        if (preset is null || !CanRename(preset))
        {
            return;
        }

        var name = _renameText!;
        await RunAsync(() => ConfigEditorService.RenamePresetAsync(presetId, name), L("presets-renamed"));
        _renamingId = null;
    }

    private async Task SetActive(string presetId, bool active)
    {
        await RunAsync(
            () => ConfigEditorService.SetPresetActiveAsync(presetId, active),
            active ? L("configs-activated-preset") : L("configs-deactivated-preset")
        );
    }

    private async Task MovePreset(string presetId, int offset)
    {
        await RunAsync(() => ConfigEditorService.MoveActivePresetAsync(presetId, offset), null);
    }

    private async Task DuplicatePreset(string presetId)
    {
        await RunAsync(() => ConfigEditorService.DuplicatePresetAsync(presetId), L("presets-duplicated"));
    }

    private async Task DeletePreset(ConfigPreset preset)
    {
        var confirmed = await DialogService.ShowMessageBoxAsync(
            L("presets-delete-title"),
            string.Format(
                ConfigEditorService.IsPresetActive(preset.Id) ? L("presets-delete-active-message") : L("presets-delete-message"),
                preset.Name
            ),
            yesText: L("configs-delete-preset"),
            cancelText: L("presets-cancel")
        );

        if (confirmed != true)
        {
            return;
        }

        await RunAsync(() => ConfigEditorService.DeletePresetAsync(preset.Id), L("configs-deleted-preset"));
    }

    private async Task RemoveKey(string presetId, ConfigPresetEntry entry)
    {
        await RunAsync(() => ConfigEditorService.RemovePresetKeyAsync(presetId, entry.ConfigId, entry.Path), L("presets-key-removed"));
    }

    private async Task ImportPreset(InputFileChangeEventArgs args)
    {
        await RunAsync(
            async () =>
            {
                await using var stream = args.File.OpenReadStream(MaxImportBytes);
                using var reader = new StreamReader(stream);
                await ConfigEditorService.ImportPresetAsync(await reader.ReadToEndAsync());
            },
            L("presets-imported")
        );
    }

    private async Task RunAsync(Func<Task> action, string? successMessage)
    {
        _isBusy = true;

        try
        {
            await action();

            if (successMessage is not null)
            {
                Snackbar.Add(successMessage, Severity.Success);
            }

            await OnPresetsChanged.InvokeAsync();
        }
        catch (Exception exception)
        {
            Snackbar.Add(exception.InnerException?.Message ?? exception.Message, Severity.Error);
        }
        finally
        {
            _isBusy = false;
            await LoadEntriesAsync();
        }
    }

    private bool HasDrift(ConfigPreset preset)
    {
        return ConfigEditorService.GetPresetDrift(preset.Id).Count > 0;
    }

    private ConfigPresetDrift? FindDrift(string presetId, ConfigPresetEntry entry)
    {
        return ConfigEditorService
            .GetPresetDrift(presetId, entry.ConfigId)
            .FirstOrDefault(drift => string.Equals(drift.Path, entry.DisplayPath, StringComparison.Ordinal));
    }

    private string GetMoreLabel(ConfigPreset preset, int entryCount, bool expanded)
    {
        if (entryCount <= PreviewEntryCount)
        {
            return expanded ? L("presets-done") : L("presets-manage-changes");
        }

        if (expanded)
        {
            return L("presets-show-fewer");
        }

        var configCount = preset.Configs.Count;
        var configs = configCount == 1 ? L("presets-config-count-one") : string.Format(L("presets-config-count"), configCount);
        return string.Format(L("presets-more-changes"), entryCount - PreviewEntryCount, configs);
    }

    private string FormatPath(ConfigPreset preset, ConfigPresetEntry entry)
    {
        var path = entry.DisplayPath.TrimStart('/').Replace('/', '.');
        return preset.Configs.Count > 1 ? $"{ConfigEditorService.GetConfigDisplayName(entry.ConfigId)} › {path}" : path;
    }

    private string GetCardClass(bool isActive, bool hasDrift)
    {
        if (hasDrift)
        {
            return "config-preset-card config-preset-card-drift";
        }

        return isActive ? "config-preset-card config-preset-card-on" : "config-preset-card";
    }

    private string GetFilterClass(PresetFilter filter)
    {
        return _filter == filter ? "sic-segment-item sic-segment-item-active" : "sic-segment-item";
    }

    private string FormatDrift(ConfigPresetDrift drift)
    {
        return drift.Current is null
            ? L("presets-drift-removed")
            : string.Format(L("presets-drift-changed"), FormatValue(drift.Baseline), FormatValue(drift.Current));
    }

    private string FormatValue(JsonNode? value)
    {
        var json = value?.ToJsonString() ?? L("configs-preset-drift-unset");
        return json.Length > 40 ? $"{json[..37]}..." : json;
    }

    private string L(string key)
    {
        return WebLocalizationService.GetText(key);
    }

    private enum PresetFilter
    {
        All,
        On,
        Off,
    }
}
