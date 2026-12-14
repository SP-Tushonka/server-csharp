using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Components.Web;
using MudBlazor;
using SPTarkov.Server.Core.Loaders;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Utils.Json;
using SPTarkov.Server.Web.Models.Configs;

namespace SPTarkov.Server.Web.Pages.Configs;

public partial class ConfigEditorPage
{
    private static readonly JsonSerializerOptions _editorJsonSerializerOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
    private static readonly IReadOnlyDictionary<string, bool> _emptyAddableObjectPaths = new Dictionary<string, bool>();
    private static readonly IReadOnlySet<string> _emptyIgnoredSectionPaths = new HashSet<string>();

    private List<ConfigEditorConfigSummary> _configs = [];
    private List<ConfigPreset> _presets = [];
    private ConfigEditorSnapshot? _snapshot;
    private JsonNode? _editorNode;
    private ConfigEditorConfigSource _selectedConfigSource = ConfigEditorConfigSource.Server;
    private string _selectedConfigId = string.Empty;
    private string _searchText = string.Empty;
    private string _editorJson = string.Empty;
    private string _lastLoadedJson = string.Empty;

    // What a preset save diffs against. Unlike _lastLoadedJson it survives applying to runtime
    private string _presetOriginJson = string.Empty;
    private JsonNode? _presetOriginNode;
    private string _sourceLabel = string.Empty;
    private string? _editorParseError;

    private string? _newPresetName;
    private bool _savingAsNewPreset;
    private string? _createPresetName;
    private bool _creatingPreset;

    // Preset being edited, null while the running config is edited
    private string? _previewPresetId;
    private JsonObject? _presetPatch;
    private JsonNode? _presetBaseNode;
    private bool _presetOnly;
    private int _activeTab;
    private bool _viewingDisk;
    private bool _showJsonEditor;
    private bool _showPendingChanges;
    private IReadOnlyList<ConfigPresetEntry> _pendingChanges = [];
    private string? _pendingChangesError;
    private string? _loadError;
    private string _loadingTitle = string.Empty;
    private string _loadingMessage = string.Empty;
    private bool _isLoading = true;
    private bool _isWorking;

    private bool IsLoadingOverlayVisible
    {
        get { return _isLoading || _isWorking; }
    }

    private ConfigEditorConfigSummary? SelectedConfig
    {
        get { return _configs.FirstOrDefault(config => string.Equals(config.Id, _selectedConfigId, StringComparison.Ordinal)); }
    }

    private int ServerConfigCount
    {
        get { return _configs.Count(config => !config.IsRegisteredConfig); }
    }

    private int ModConfigCount
    {
        get { return _configs.Count(config => config.IsRegisteredConfig); }
    }

    private bool ShowingModConfigs
    {
        get { return _selectedConfigSource == ConfigEditorConfigSource.Mod; }
    }

    private string ConfigListTitle
    {
        get { return ShowingModConfigs ? L("configs-mod-configs") : L("configs-server-configs"); }
    }

    private ICollection<ConfigEditorConfigSummary> FilteredConfigs
    {
        get
        {
            var sourceConfigs = _configs.Where(config => config.IsRegisteredConfig == ShowingModConfigs);

            if (string.IsNullOrWhiteSpace(_searchText))
            {
                return sourceConfigs.ToList();
            }

            var searchText = _searchText.Trim();
            return sourceConfigs
                .Where(config =>
                    config.DisplayName.Contains(searchText, StringComparison.OrdinalIgnoreCase)
                    || config.FileName.Contains(searchText, StringComparison.OrdinalIgnoreCase)
                )
                .ToList();
        }
    }

    private bool PresetsAvailable
    {
        get { return SelectedConfig?.SupportsPresets == true; }
    }

    private IReadOnlyList<ConfigPresetDrift> SelectedPresetDrift
    {
        get
        {
            return PresetsAvailable && !string.IsNullOrWhiteSpace(_previewPresetId)
                ? ConfigEditorService.GetPresetDrift(_previewPresetId, _selectedConfigId)
                : [];
        }
    }

    private ConfigPreset? EditedPreset
    {
        get { return _previewPresetId is null ? null : ConfigEditorService.GetPreset(_previewPresetId); }
    }

    private IReadOnlyList<ConfigPreset> OrderedPresets
    {
        get
        {
            var active = ActivePresets;
            return active.Concat(_presets.Where(preset => !ConfigEditorService.IsPresetActive(preset.Id))).ToList();
        }
    }

    private IReadOnlyList<ConfigPreset> ActivePresets
    {
        get
        {
            return ConfigEditorService.GetActivePresetIds().Reverse().Select(ConfigEditorService.GetPreset).OfType<ConfigPreset>().ToList();
        }
    }

    private int ActivePresetCount
    {
        get { return ConfigEditorService.GetActivePresetIds().Count; }
    }

    private bool EditorModified
    {
        get { return !string.Equals(_editorJson, _lastLoadedJson, StringComparison.Ordinal); }
    }

    protected override void OnInitialized()
    {
        InitializeLocalizedText();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        await base.OnAfterRenderAsync(firstRender);

        if (!firstRender)
        {
            return;
        }

        try
        {
            InitializeLocalizedText();
            await Task.Yield();
            await ConfigEditorService.EnsurePresetsLoadedAsync();
            await RefreshSummariesAsync();
            SelectFirstConfigInCurrentSource();

            if (!string.IsNullOrWhiteSpace(_selectedConfigId))
            {
                await LoadSnapshotAsync(loadCleanDisk: false);
            }
        }
        catch (Exception exception)
        {
            _loadError = GetErrorMessage(exception);
        }
        finally
        {
            _isLoading = false;
        }

        StateHasChanged();
    }

    private async Task SelectConfigSource(ConfigEditorConfigSource configSource)
    {
        if (_isWorking || _selectedConfigSource == configSource)
        {
            return;
        }

        _selectedConfigSource = configSource;
        _searchText = string.Empty;
        SelectFirstConfigInCurrentSource();

        if (string.IsNullOrWhiteSpace(_selectedConfigId))
        {
            ClearEditor();
            return;
        }

        _loadingTitle = L("configs-loading-config");
        _loadingMessage = string.Format(L("configs-preparing-config"), SelectedConfig?.DisplayName ?? L("configs-selected-config"));
        _isWorking = true;
        await RenderLoadingOverlayAsync();

        try
        {
            await LoadSnapshotAsync(loadCleanDisk: false);
        }
        catch (Exception exception)
        {
            ClearEditor();
            Snackbar.Add(GetErrorMessage(exception), Severity.Error);
        }
        finally
        {
            _isWorking = false;
        }
    }

    private async Task SelectConfig(string configId)
    {
        if (_isWorking)
        {
            return;
        }

        if (string.Equals(_selectedConfigId, configId, StringComparison.Ordinal))
        {
            _activeTab = 0;
            return;
        }

        var previousConfigId = _selectedConfigId;
        _selectedConfigId = configId;
        _viewingDisk = false;
        _activeTab = 0;
        _loadingTitle = L("configs-loading-config");
        _loadingMessage = string.Format(L("configs-preparing-config"), SelectedConfig?.DisplayName ?? L("configs-selected-config"));
        _isWorking = true;
        await RenderLoadingOverlayAsync();

        try
        {
            if (_previewPresetId is not null && PresetsAvailable && EditedPreset is not null)
            {
                await LoadPresetViewAsync(_previewPresetId);
            }
            else
            {
                await LoadSnapshotAsync(loadCleanDisk: false);
            }
        }
        catch (Exception exception)
        {
            _selectedConfigId = previousConfigId;
            Snackbar.Add(GetErrorMessage(exception), Severity.Error);
        }
        finally
        {
            _isWorking = false;
        }
    }

    private async Task LoadCurrentServer()
    {
        _viewingDisk = false;
        await RunEditorActionAsync(
            async () => await LoadSnapshotAsync(loadCleanDisk: false),
            L("configs-loaded-current-runtime"),
            L("configs-loading-runtime"),
            L("configs-preparing-current-runtime")
        );
    }

    private async Task LoadCleanFromDisk()
    {
        _viewingDisk = true;
        await RunEditorActionAsync(
            async () => await LoadSnapshotAsync(loadCleanDisk: true),
            L("configs-loaded-clean-disk"),
            L("configs-loading-clean"),
            L("configs-preparing-clean-snapshot")
        );
    }

    private void OnEditorJsonChanged(string value)
    {
        _editorJson = value;
        TryRefreshStructuredEditor(value);
        RefreshPendingChanges();
    }

    private void OnStructuredEditorChanged(JsonNode? value)
    {
        _editorNode = value;
        _editorJson = SerializeEditorNode(value);
        _editorParseError = null;
        RefreshPendingChanges();
    }

    // Unsaved edits move along, so they can be saved to the opened preset
    private async Task OpenPresetInEditor(ConfigPresetEditRequest request)
    {
        var preset = ConfigEditorService.GetPreset(request.PresetId);

        if (preset is null)
        {
            return;
        }

        var configId = FindPresetConfig(request.ConfigId) is null ? GetConfigFor(preset) : request.ConfigId;

        if (string.IsNullOrWhiteSpace(configId))
        {
            return;
        }

        var carriedEdits = configId == _selectedConfigId ? GetUnsavedEdits() : null;
        _activeTab = 0;
        _creatingPreset = false;
        _savingAsNewPreset = false;
        _selectedConfigId = configId;
        _selectedConfigSource = SelectedConfig?.IsRegisteredConfig == true ? ConfigEditorConfigSource.Mod : ConfigEditorConfigSource.Server;

        await RunEditorActionAsync(
            async () =>
            {
                await LoadPresetViewAsync(preset.Id);
                ApplyUnsavedEdits(carriedEdits);
            },
            string.Format(L("configs-preset-opened"), preset.Name),
            L("configs-loading-config"),
            string.Format(L("configs-preparing-config"), ConfigEditorService.GetConfigDisplayName(configId))
        );
    }

    private async Task EditPreset(string presetId)
    {
        await OpenPresetInEditor(new ConfigPresetEditRequest(presetId, string.Empty));
    }

    private async Task EditRunningConfig()
    {
        if (_previewPresetId is null && !_viewingDisk)
        {
            return;
        }

        var carriedEdits = GetUnsavedEdits();
        _viewingDisk = false;

        await RunEditorActionAsync(
            async () =>
            {
                await LoadSnapshotAsync(loadCleanDisk: false);
                ApplyUnsavedEdits(carriedEdits);
            },
            L("configs-loaded-current-runtime"),
            L("configs-loading-runtime"),
            L("configs-preparing-current-runtime")
        );
    }

    private async Task LoadPresetViewAsync(string presetId)
    {
        var preset = ConfigEditorService.GetPreset(presetId) ?? throw new InvalidOperationException("Preset was not found.");
        var view = await ConfigEditorService.GetPresetEditViewAsync(presetId, _selectedConfigId);

        _snapshot = await ConfigEditorService.GetSnapshotAsync(_selectedConfigId);
        SetEditorJson(view.PreviewJson, resetModified: true);
        SetPresetOrigin(view.PreviewJson);
        _presetPatch = view.Patch;
        _presetBaseNode = JsonNode.Parse(view.BaseJson);
        _previewPresetId = preset.Id;
        _viewingDisk = false;
        _sourceLabel = string.Format(L("configs-preset-source"), preset.Name);
        RefreshPresets();
        RefreshPendingChanges();
    }

    private async Task ReloadTargetAsync()
    {
        if (_previewPresetId is not null && EditedPreset is not null && PresetsAvailable)
        {
            await LoadPresetViewAsync(_previewPresetId);
        }
        else
        {
            await LoadSnapshotAsync(_viewingDisk);
        }
    }

    private JsonNode? GetUnsavedEdits()
    {
        if (!EditorModified || string.IsNullOrWhiteSpace(_presetOriginJson))
        {
            return null;
        }

        try
        {
            // A merge patch replaces lists whole, so an edited list is its own patch
            if (JsonNode.Parse(_editorJson) is JsonArray editedList)
            {
                return editedList;
            }

            var edits = JsonMergePatch.Create(JsonNode.Parse(_presetOriginJson)!.AsObject(), JsonNode.Parse(_editorJson)!.AsObject());
            return edits.Count == 0 ? null : edits;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private void ApplyUnsavedEdits(JsonNode? edits)
    {
        if (edits is null)
        {
            return;
        }

        var edited = JsonMergePatch.Apply(JsonNode.Parse(_editorJson), edits);
        SetEditorJson(SerializeEditorNode(edited), resetModified: false);
        RefreshPendingChanges();
    }

    private async Task TogglePreset(string presetId, bool active)
    {
        await RunEditorActionAsync(
            async () =>
            {
                await ConfigEditorService.SetPresetActiveAsync(presetId, active);
                await OnPresetsChanged();
            },
            active ? L("configs-activated-preset") : L("configs-deactivated-preset"),
            L("configs-applying-runtime"),
            L("configs-copying-runtime-values")
        );
    }

    private async Task StartNewPreset()
    {
        if (!PresetsAvailable)
        {
            await SelectConfigSource(ConfigEditorConfigSource.Server);
        }

        _activeTab = 0;
        _creatingPreset = true;
        _createPresetName = null;
    }

    private void CancelNewPreset()
    {
        _creatingPreset = false;
        _createPresetName = null;
    }

    private async Task OnCreatePresetKeyUp(KeyboardEventArgs args)
    {
        if (args.Key == "Enter")
        {
            await CreatePreset();
        }
        else if (args.Key == "Escape")
        {
            CancelNewPreset();
        }
    }

    private async Task CreatePreset()
    {
        if (_isWorking || string.IsNullOrWhiteSpace(_createPresetName))
        {
            return;
        }

        ConfigPreset preset;

        try
        {
            preset = await ConfigEditorService.CreatePresetAsync(_createPresetName);
        }
        catch (InvalidOperationException exception)
        {
            Snackbar.Add(exception.Message, Severity.Error);
            return;
        }

        RefreshPresets();
        await OpenPresetInEditor(new ConfigPresetEditRequest(preset.Id, _selectedConfigId));
    }

    private async Task OnPresetsChanged()
    {
        RefreshPresets();
        await RefreshSummariesAsync();

        if (_previewPresetId is not null && EditedPreset is null)
        {
            _previewPresetId = null;
            await LoadSnapshotAsync(loadCleanDisk: false);
            return;
        }

        if (!EditorModified && !string.IsNullOrWhiteSpace(_selectedConfigId))
        {
            await ReloadTargetAsync();
        }
    }

    private void TogglePendingChanges()
    {
        _showPendingChanges = !_showPendingChanges;
        RefreshPendingChanges();
    }

    private void RefreshPendingChanges()
    {
        if (!_showPendingChanges || string.IsNullOrWhiteSpace(_selectedConfigId) || string.IsNullOrWhiteSpace(_presetOriginJson))
        {
            _pendingChanges = [];
            _pendingChangesError = null;
            return;
        }

        try
        {
            _pendingChanges = ConfigEditorService.GetPendingChanges(_selectedConfigId, _presetOriginJson, _editorJson);
            _pendingChangesError = null;
        }
        catch (Exception exception)
        {
            _pendingChanges = [];
            _pendingChangesError = GetErrorMessage(exception);
        }
    }

    private string FormatPresetDrift(ConfigPresetDrift entry)
    {
        if (entry.Current is null)
        {
            return string.Format(L("configs-preset-drift-removed"), entry.Path);
        }

        return string.Format(
            L("configs-preset-drift-changed"),
            entry.Path,
            FormatDriftValue(entry.Baseline),
            FormatDriftValue(entry.Current)
        );
    }

    private string FormatDriftValue(JsonNode? value)
    {
        var json = value?.ToJsonString() ?? L("configs-preset-drift-unset");
        return json.Length > 60 ? $"{json[..57]}..." : json;
    }

    private async Task FormatEditor()
    {
        await RunEditorActionAsync(
            () =>
            {
                SetEditorJson(ConfigEditorService.FormatJson(_selectedConfigId, _editorJson), resetModified: false);
                return Task.CompletedTask;
            },
            L("configs-formatted-json"),
            L("configs-formatting-json"),
            L("configs-rebuilding-editor-snapshot")
        );
    }

    private async Task ValidateEditor()
    {
        await RunEditorActionAsync(
            () =>
            {
                ConfigEditorService.ValidateJson(_selectedConfigId, _editorJson);
                return Task.CompletedTask;
            },
            L("configs-json-valid"),
            L("configs-validating-json"),
            L("configs-checking-runtime-type")
        );
    }

    private async Task ApplyToRuntime()
    {
        await RunEditorActionAsync(
            async () =>
            {
                SetEditorJson(await ConfigEditorService.ApplyToRuntimeAsync(_selectedConfigId, _editorJson), resetModified: true);
                _sourceLabel = GetLoadedSourceLabel(loadCleanDisk: false);
                await RefreshSummariesAsync();
                _snapshot = await ConfigEditorService.GetSnapshotAsync(_selectedConfigId);
            },
            L("configs-applied-runtime"),
            L("configs-applying-runtime"),
            L("configs-copying-runtime-values")
        );
    }

    private async Task SaveToDisk()
    {
        if (SelectedConfig?.IsRegisteredConfig != true)
        {
            Snackbar.Add(L("configs-server-save-to-disk-blocked"), Severity.Warning);
            return;
        }

        await RunEditorActionAsync(
            async () =>
            {
                var formattedJson = ConfigEditorService.FormatJson(_selectedConfigId, _editorJson);
                await ConfigEditorService.SaveToDiskAsync(_selectedConfigId, formattedJson);
                SetEditorJson(formattedJson, resetModified: true);
                _sourceLabel = L("configs-saved-disk-source");
                await RefreshSummariesAsync();
                _snapshot = await ConfigEditorService.GetSnapshotAsync(_selectedConfigId);
            },
            L("configs-saved-disk"),
            L("configs-saving-disk"),
            L("configs-writing-save-target")
        );
    }

    private async Task SaveToEditedPreset()
    {
        var preset = EditedPreset;

        if (preset is null)
        {
            return;
        }

        await SavePresetAsync(preset.Name);
    }

    // The new preset holds only the unsaved edits, not the keys of the preset being edited
    private async Task SaveAsNewPreset()
    {
        var name = _newPresetName?.Trim() ?? string.Empty;

        if (_presets.Any(preset => string.Equals(preset.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            Snackbar.Add(string.Format(L("configs-preset-name-taken"), name), Severity.Error);
            return;
        }

        await SavePresetAsync(name);
        _savingAsNewPreset = false;
        _newPresetName = null;
    }

    private async Task SavePresetAsync(string presetName)
    {
        await RunEditorActionAsync(
            async () =>
            {
                var preset = await ConfigEditorService.SavePresetAsync(_selectedConfigId, presetName, _presetOriginJson, _editorJson);
                await RefreshSummariesAsync();
                await LoadPresetViewAsync(preset.Id);

                if (!ConfigEditorService.IsPresetActive(preset.Id))
                {
                    var presetId = preset.Id;
                    Snackbar.Add(
                        string.Format(L("configs-saved-inactive-preset"), preset.Name),
                        Severity.Info,
                        options =>
                        {
                            options.Action = L("configs-activate-preset");
                            options.ActionColor = Color.Warning;
                            options.OnClick = _ => TogglePreset(presetId, true);
                        }
                    );
                }
            },
            L("configs-saved-preset"),
            L("configs-saving-preset"),
            L("configs-capturing-config-set")
        );
    }

    private async Task DiscardEdits()
    {
        await RunEditorActionAsync(
            ReloadTargetAsync,
            L("configs-discarded"),
            L("configs-loading-config"),
            L("configs-preparing-snapshots")
        );
    }

    private async Task LoadSnapshotAsync(bool loadCleanDisk)
    {
        if (string.IsNullOrWhiteSpace(_selectedConfigId))
        {
            return;
        }

        _snapshot = await ConfigEditorService.GetSnapshotAsync(_selectedConfigId);
        SetEditorJson(loadCleanDisk ? _snapshot.CleanJson : _snapshot.RuntimeJson, resetModified: true);
        SetPresetOrigin(_editorJson);
        _sourceLabel = GetLoadedSourceLabel(loadCleanDisk);
        ClearPresetMode();
        RefreshPresets();
        RefreshPendingChanges();
    }

    private async Task RefreshSummariesAsync()
    {
        _configs = (await ConfigEditorService.GetConfigSummariesAsync()).ToList();
    }

    private void RefreshPresets()
    {
        _presets = ConfigEditorService.GetPresets().ToList();
    }

    private void SelectFirstConfigInCurrentSource()
    {
        _selectedConfigId = _configs.FirstOrDefault(config => config.IsRegisteredConfig == ShowingModConfigs)?.Id ?? string.Empty;
    }

    private void ClearEditor()
    {
        _snapshot = null;
        _editorNode = null;
        _editorJson = string.Empty;
        _lastLoadedJson = string.Empty;
        SetPresetOrigin(string.Empty);
        _editorParseError = null;
        ClearPresetMode();
        _sourceLabel = L("configs-no-config-selected");
        RefreshPresets();
        RefreshPendingChanges();
    }

    private void ClearPresetMode()
    {
        _previewPresetId = null;
        _presetPatch = null;
        _presetBaseNode = null;
    }

    private void SetPresetOrigin(string json)
    {
        _presetOriginJson = json;

        try
        {
            _presetOriginNode = string.IsNullOrWhiteSpace(json) ? null : JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            _presetOriginNode = null;
        }
    }

    private void SetEditorJson(string json, bool resetModified)
    {
        _editorJson = json;

        if (resetModified)
        {
            _lastLoadedJson = json;
        }

        TryRefreshStructuredEditor(json);
    }

    private void TryRefreshStructuredEditor(string json)
    {
        try
        {
            _editorNode = JsonNode.Parse(json);
            _editorParseError = null;
        }
        catch (JsonException exception)
        {
            _editorParseError = exception.Message;
        }
    }

    private static string SerializeEditorNode(JsonNode? node)
    {
        return node?.ToJsonString(_editorJsonSerializerOptions) ?? "null";
    }

    private async Task RunEditorActionAsync(Func<Task> action, string successMessage, string loadingTitle, string loadingMessage)
    {
        if (_isWorking || string.IsNullOrWhiteSpace(_selectedConfigId))
        {
            return;
        }

        _isWorking = true;
        _loadingTitle = loadingTitle;
        _loadingMessage = loadingMessage;
        await RenderLoadingOverlayAsync();

        try
        {
            await action();
            Snackbar.Add(successMessage, Severity.Success);
        }
        catch (Exception exception)
        {
            Snackbar.Add(GetErrorMessage(exception), Severity.Error);
        }
        finally
        {
            _isWorking = false;
        }
    }

    private async Task RenderLoadingOverlayAsync()
    {
        await InvokeAsync(StateHasChanged);
        await Task.Delay(75);
    }

    private string GetConfigButtonClass(ConfigEditorConfigSummary config)
    {
        return _activeTab == 0 && string.Equals(config.Id, _selectedConfigId, StringComparison.Ordinal)
            ? "sic-list-item sic-list-item-accent config-list-item"
            : "sic-list-item config-list-item";
    }

    private static string GetTargetClass(bool selected)
    {
        return selected ? "sic-tab sic-tab-active config-target" : "sic-tab config-target";
    }

    private bool IsEditingPreset(string presetId)
    {
        return _activeTab == 0 && presetId == _previewPresetId;
    }

    private ConfigEditorConfigSummary? FindPresetConfig(string configId)
    {
        return _configs.FirstOrDefault(config => config.Id == configId && config.SupportsPresets);
    }

    private string GetConfigFor(ConfigPreset preset)
    {
        if (PresetsAvailable)
        {
            return _selectedConfigId;
        }

        var presetConfig = preset.Configs.Keys.FirstOrDefault(configId => FindPresetConfig(configId) is not null);
        return presetConfig ?? _configs.FirstOrDefault(config => !config.IsRegisteredConfig)?.Id ?? string.Empty;
    }

    private string? GetConfigPresetLabel(string configId)
    {
        if (FindPresetConfig(configId) is null)
        {
            return null;
        }

        var presets = ActivePresets.Where(preset => preset.Configs.ContainsKey(configId)).ToList();

        return presets.Count switch
        {
            0 => null,
            1 => presets[0].Name,
            _ => $"{presets[0].Name} +{presets.Count - 1}",
        };
    }

    private string FormatPresetSummary(ConfigPreset preset)
    {
        var keyCount = preset.Configs.Values.Sum(JsonMergePatch.CountKeys);

        if (keyCount == 0)
        {
            return L("configs-preset-empty");
        }

        var keys = keyCount == 1 ? L("presets-key-count-one") : string.Format(L("presets-key-count"), keyCount);
        var configs =
            preset.Configs.Count == 1 ? L("presets-config-count-one") : string.Format(L("presets-config-count"), preset.Configs.Count);
        return $"{keys} · {configs}";
    }

    private static int CountPresetKeys(ConfigPreset preset, string configId)
    {
        return preset.Configs.TryGetValue(configId, out var patch) ? JsonMergePatch.CountKeys(patch) : 0;
    }

    private static string GetSegmentClass(bool active)
    {
        return active ? "sic-segment-item sic-segment-item-active" : "sic-segment-item";
    }

    private string GetLoadedSourceLabel(bool loadCleanDisk)
    {
        if (SelectedConfig?.IsRegisteredConfig == true)
        {
            return loadCleanDisk ? L("configs-registered-disk-config") : L("configs-current-registered-runtime");
        }

        return loadCleanDisk ? L("configs-clean-disk-copy") : L("configs-current-runtime-di");
    }

    private void InitializeLocalizedText()
    {
        if (string.IsNullOrWhiteSpace(_sourceLabel))
        {
            _sourceLabel = L("configs-no-config-selected");
        }

        if (string.IsNullOrWhiteSpace(_loadingTitle))
        {
            _loadingTitle = L("configs-loading-editor");
        }

        if (string.IsNullOrWhiteSpace(_loadingMessage))
        {
            _loadingMessage = L("configs-preparing-snapshots");
        }
    }

    private string L(string key)
    {
        return WebLocalizationService.GetText(key);
    }

    private static string GetErrorMessage(Exception exception)
    {
        return exception.InnerException is null ? exception.Message : $"{exception.Message} {exception.InnerException.Message}";
    }

    private enum ConfigEditorConfigSource
    {
        Server,
        Mod,
    }
}
