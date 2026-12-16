using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Loaders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;
using SPTarkov.Server.Web.Models.Configs;

namespace SPTarkov.Server.Web.Services;

[Injectable(InjectionType.Singleton)]
public class ConfigEditorService
{
    private static readonly string _configDirectory = Path.Combine("SPT_Data", "configs");

    // JSON pointer paths listed here are hidden from the structured Controls tab only.
    private static readonly string[] _ignoredStructuredEditorSectionPaths =
    [
        "/kind",
        "/projectName",
        "/compatibleTarkovVersion",
        "/serverName",
        "/serverStartTime",
        "/release",
    ];

    private static readonly IReadOnlyDictionary<ConfigTypes, string[]> _ignoredStructuredEditorSectionPathsByConfig =
        new Dictionary<ConfigTypes, string[]>();

    private readonly IServiceProvider _serviceProvider;
    private readonly JsonUtil _jsonUtil;
    private readonly IEnumerable<IConfigEditorConfigProvider> _configProviders;
    private readonly ILogger<ConfigEditorService> _logger;
    private readonly Dictionary<string, ConfigPreset> _presets = [];
    private readonly List<string> _activePresetIds = [];
    private readonly Dictionary<string, List<ConfigPresetDrift>> _driftByPresetId = [];
    private readonly Lock _presetLock = new();

    // What mods changed in the server configs while loading, so turning a preset off brings the mod's value back
    private readonly Dictionary<string, JsonObject> _modChangesByConfigId = [];

    // Values of mod configs without a file, from before a preset changed them
    private readonly Dictionary<string, JsonObject> _filelessModConfigs = [];

    // Preset changes await runtime applies while holding this, which a lock does not allow
    private readonly SemaphoreSlim _presetChangeGate = new(1, 1);
    private bool _presetsLoaded;

    public ConfigEditorService(
        IServiceProvider serviceProvider,
        JsonUtil jsonUtil,
        IEnumerable<IConfigEditorConfigProvider> configProviders,
        ILogger<ConfigEditorService> logger
    )
    {
        _serviceProvider = serviceProvider;
        _jsonUtil = jsonUtil;
        _configProviders = configProviders;
        _logger = logger;
    }

    public async Task<IReadOnlyList<ConfigEditorConfigSummary>> GetConfigSummariesAsync()
    {
        var cleanConfigs = await ConfigLoader.Initialize(applyPresets: true);
        var summaries = new List<ConfigEditorConfigSummary>();

        foreach (var descriptor in GetConfigDescriptors())
        {
            summaries.Add(await BuildSummaryAsync(descriptor, cleanConfigs));
        }

        return summaries.OrderBy(summary => summary.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<ConfigEditorSnapshot> GetSnapshotAsync(string configId)
    {
        var descriptor = GetConfigDescriptor(configId);
        var cleanConfigs = descriptor.ConfigType is null ? null : await ConfigLoader.Initialize(applyPresets: true);
        var summary = await BuildSummaryAsync(descriptor, cleanConfigs);
        var runtimeConfig = GetRuntimeConfig(descriptor);
        var cleanConfig = await GetCleanConfigAsync(descriptor, cleanConfigs);
        var runtimeJson = Serialize(runtimeConfig, summary.RuntimeType);
        var cleanJson = Serialize(cleanConfig, summary.RuntimeType);

        return new ConfigEditorSnapshot(
            summary,
            runtimeJson,
            cleanJson,
            summary.ModifiedByMods,
            BuildAddableObjectPaths(runtimeJson, cleanJson, summary.RuntimeType),
            descriptor.IgnoredSectionPaths
        );
    }

    public string FormatJson(string configId, string json)
    {
        var descriptor = GetConfigDescriptor(configId);
        var runtimeType = descriptor.RuntimeType;
        var deserialized = DeserializeConfig(json, runtimeType);
        return Serialize(deserialized, runtimeType);
    }

    public void ValidateJson(string configId, string json)
    {
        _ = FormatJson(configId, json);
    }

    public string ApplyToRuntime(string configId, string json)
    {
        return ApplyToRuntimeAsync(configId, json).GetAwaiter().GetResult();
    }

    public async Task<string> ApplyToRuntimeAsync(string configId, string json)
    {
        var descriptor = GetConfigDescriptor(configId);
        var runtimeType = descriptor.RuntimeType;
        var runtimeConfig = GetRuntimeConfig(descriptor);
        var editedConfig = DeserializeConfig(json, runtimeType);

        if (descriptor.Registration?.ApplyToRuntimeAsync is not null)
        {
            await descriptor.Registration.ApplyToRuntimeAsync(editedConfig, CancellationToken.None);
        }
        else
        {
            CopyWritableProperties(editedConfig, runtimeConfig, runtimeType);
        }

        if (descriptor.Registration?.OnAppliedToRuntimeAsync is not null)
        {
            await descriptor.Registration.OnAppliedToRuntimeAsync(GetRuntimeConfig(descriptor), CancellationToken.None);
        }

        return Serialize(GetRuntimeConfig(descriptor), runtimeType);
    }

    public async Task SaveToDiskAsync(string configId, string json)
    {
        var descriptor = GetConfigDescriptor(configId);
        var config = DeserializeConfig(json, descriptor.RuntimeType);

        await SaveConfigAsync(descriptor, config, CancellationToken.None);
    }

    /// <summary>
    ///     Load presets from disk once, migrating presets saved as full config snapshots
    /// </summary>
    public async Task EnsurePresetsLoadedAsync()
    {
        await _presetChangeGate.WaitAsync();

        try
        {
            if (_presetsLoaded)
            {
                return;
            }

            var defaults = await LoadDefaultsAsync();
            MigrateLegacyPresets(defaults);

            var presets = ConfigPresetStore.ReadAll(_logger);
            var activeIds = ConfigPresetStore.ReadActiveIds(_logger);

            lock (_presetLock)
            {
                foreach (var preset in presets)
                {
                    if (_presets.TryAdd(preset.Id, preset))
                    {
                        _driftByPresetId[preset.Id] = FindDrift(preset, defaults);
                    }
                }

                _activePresetIds.AddRange(activeIds.Where(_presets.ContainsKey).Distinct());
            }

            CaptureModChanges(defaults);
            _presetsLoaded = true;
        }
        finally
        {
            _presetChangeGate.Release();
        }
    }

    public static bool ActivePresetsHoldModConfigs()
    {
        foreach (var preset in ConfigPresetStore.ReadStartupState().Active)
        {
            foreach (var configId in preset.Configs.Keys)
            {
                if (IsModConfig(configId))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    ///     Set active preset values in the mod configs that use presets and already exist. Mods that create theirs later
    ///     get them from <see cref="ApplyPresetsAfterModsLoadAsync" />
    /// </summary>
    public void ApplyPresetsBeforeModsLoad()
    {
        var activePresets = ConfigPresetStore.ReadStartupState().Active;

        foreach (var provider in _configProviders)
        {
            try
            {
                foreach (var registration in provider.GetConfigs())
                {
                    ApplyPresetsToModConfig(BuildRegisteredDescriptor(registration), activePresets);
                }
            }
            catch (Exception exception)
            {
                _logger.LogDebug(
                    "{Provider} has no config to change before it loads: {Message}",
                    provider.GetType().FullName,
                    exception.Message
                );
            }
        }
    }

    /// <summary>
    ///     Set active preset values again in the mod configs that use presets, for mods that load their config late.
    ///     A config that fails is logged and keeps the mod's values
    /// </summary>
    public async Task ApplyPresetsAfterModsLoadAsync()
    {
        await EnsurePresetsLoadedAsync();
        await _presetChangeGate.WaitAsync();

        try
        {
            foreach (var presetId in GetActivePresetIds())
            {
                foreach (var config in GetPreset(presetId)!.Configs)
                {
                    if (!IsModConfig(config.Key))
                    {
                        continue;
                    }

                    try
                    {
                        await ApplyActivePresetsToRuntimeAsync([config]);
                    }
                    catch (Exception exception)
                    {
                        _logger.LogError("Config presets could not be applied to {ConfigId}: {Message}", config.Key, exception.Message);
                    }
                }
            }
        }
        finally
        {
            _presetChangeGate.Release();
        }
    }

    private static bool IsModConfig(string configId)
    {
        return !Enum.TryParse<ConfigTypes>(configId, out _);
    }

    public IReadOnlyList<ConfigPreset> GetPresets()
    {
        lock (_presetLock)
        {
            return _presets.Values.OrderBy(preset => preset.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    public ConfigPreset? GetPreset(string presetId)
    {
        lock (_presetLock)
        {
            return _presets.GetValueOrDefault(presetId);
        }
    }

    public bool IsPresetActive(string presetId)
    {
        lock (_presetLock)
        {
            return _activePresetIds.Contains(presetId);
        }
    }

    /// <summary>
    ///     Find the keys a preset overrides whose SPT default changed since it was saved
    /// </summary>
    /// <param name="presetId">Preset to check</param>
    /// <param name="configId">Config to check, null for all of them</param>
    /// <returns>Changed defaults, empty when the preset is unknown</returns>
    public IReadOnlyList<ConfigPresetDrift> GetPresetDrift(string presetId, string? configId = null)
    {
        lock (_presetLock)
        {
            var drift = _driftByPresetId.GetValueOrDefault(presetId) ?? [];
            return configId is null ? drift.ToList() : drift.Where(entry => entry.ConfigId == configId).ToList();
        }
    }

    /// <summary>
    ///     Get a config with and without a preset. This also works for configs the preset does not change yet
    /// </summary>
    /// <param name="presetId">Preset to edit</param>
    /// <param name="configId">Config to show</param>
    /// <returns>The config JSON on both sides and the preset's changes</returns>
    public async Task<ConfigPresetEditView> GetPresetEditViewAsync(string presetId, string configId)
    {
        var preset = GetPreset(presetId) ?? throw new InvalidOperationException("This preset no longer exists.");
        var patch = preset.Configs.GetValueOrDefault(configId)?.DeepClone().AsObject() ?? [];
        var presetBase = BuildPresetBase(GetPresetDefaults(await LoadDefaultsAsync(), configId), presetId);
        var preview = JsonMergePatch.Apply(presetBase.DeepClone(), patch);

        return new ConfigPresetEditView(
            FormatJson(configId, presetBase.ToJsonString()),
            FormatJson(configId, preview!.ToJsonString()),
            patch
        );
    }

    /// <summary>
    ///     Create an inactive preset with no changes
    /// </summary>
    /// <param name="name">Name no other preset has</param>
    /// <returns>The stored preset</returns>
    public async Task<ConfigPreset> CreatePresetAsync(string name)
    {
        var trimmedName = name.Trim();

        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            throw new InvalidOperationException("Enter a name for the preset.");
        }

        await _presetChangeGate.WaitAsync();

        try
        {
            if (GetPresets().Any(other => string.Equals(other.Name, trimmedName, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException($"You already have a preset named {trimmedName}.");
            }

            var now = DateTimeOffset.Now;
            var preset = ConfigPresetStore.Write(
                new ConfigPreset
                {
                    Id = new MongoId().ToString(),
                    Name = trimmedName,
                    Configs = [],
                    Baselines = [],
                    CreatedAt = now,
                    UpdatedAt = now,
                }
            );

            lock (_presetLock)
            {
                _presets[preset.Id] = preset;
                _driftByPresetId[preset.Id] = [];
            }

            return preset;
        }
        finally
        {
            _presetChangeGate.Release();
        }
    }

    /// <summary>
    ///     Store the keys edited since the editor was loaded in the named preset, creating it when no preset has that name.
    ///     Runtime only values such as mod changes stay out because they are in both the origin and the edited JSON
    /// </summary>
    /// <param name="configId">Config being edited</param>
    /// <param name="name">Preset name</param>
    /// <param name="originJson">Editor JSON as it was loaded</param>
    /// <param name="editedJson">Editor JSON now</param>
    /// <returns>The stored preset</returns>
    public async Task<ConfigPreset> SavePresetAsync(string configId, string name, string originJson, string editedJson)
    {
        var defaults = await LoadDefaultsAsync();
        var configDefaults = GetPresetDefaults(defaults, configId);
        var descriptor = configDefaults.Descriptor;
        var presetName = string.IsNullOrWhiteSpace(name) ? $"Preset {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}" : name.Trim();
        var originNode = ToJsonObject(DeserializeConfig(originJson, descriptor.RuntimeType), descriptor.RuntimeType);
        var editedNode = ToJsonObject(DeserializeConfig(editedJson, descriptor.RuntimeType), descriptor.RuntimeType);
        var editedKeys = JsonMergePatch.Create(originNode, editedNode);

        await _presetChangeGate.WaitAsync();

        try
        {
            var existingPreset = GetPresets()
                .FirstOrDefault(preset => string.Equals(preset.Name, presetName, StringComparison.OrdinalIgnoreCase));
            var existingPatch = existingPreset?.Configs.GetValueOrDefault(configId);

            if (editedKeys.Count == 0 && existingPatch is null)
            {
                throw new InvalidOperationException("You have no changes to save in the preset.");
            }

            // Re-diffing against the base drops keys that now match it and re-saving with no edits refreshes the baseline
            var presetBase = BuildPresetBase(configDefaults, existingPreset?.Id);
            var combined = existingPatch is null ? editedKeys : JsonMergePatch.Combine(existingPatch, editedKeys);

            if (existingPatch is not null && existingPreset!.Baselines.TryGetValue(configId, out var existingBaseline))
            {
                var drifted = ConfigPresetDrift.Find(configId, configDefaults.Values, existingPatch, existingBaseline);

                foreach (var removed in drifted.Where(entry => entry.Current is null))
                {
                    RemovePath(combined, removed.Path.Split('/', StringSplitOptions.RemoveEmptyEntries));
                }
            }

            var patch = JsonMergePatch.Create(presetBase, JsonMergePatch.Apply(presetBase.DeepClone(), combined)!.AsObject());
            var now = DateTimeOffset.Now;

            Dictionary<string, JsonObject> configs = existingPreset is null
                ? []
                : new Dictionary<string, JsonObject>(existingPreset.Configs);
            Dictionary<string, JsonObject> baselines = existingPreset is null
                ? []
                : new Dictionary<string, JsonObject>(existingPreset.Baselines);
            var previousPatch = configs.GetValueOrDefault(configId);

            if (patch.Count == 0)
            {
                configs.Remove(configId);
                baselines.Remove(configId);
            }
            else
            {
                configs[configId] = patch;
                baselines[configId] = JsonMergePatch.Select(configDefaults.Values, patch);
            }

            var preset = existingPreset is null
                ? new ConfigPreset
                {
                    Id = new MongoId().ToString(),
                    Name = presetName,
                    Configs = configs,
                    Baselines = baselines,
                    CreatedAt = now,
                    UpdatedAt = now,
                }
                : existingPreset with
                {
                    Configs = configs,
                    Baselines = baselines,
                    UpdatedAt = now,
                };

            preset = ConfigPresetStore.Write(preset);
            var drift = FindDrift(preset, defaults);

            lock (_presetLock)
            {
                _presets[preset.Id] = preset;
                _driftByPresetId[preset.Id] = drift;
            }

            if (IsPresetActive(preset.Id))
            {
                List<KeyValuePair<string, JsonObject>> touched = [new(configId, patch)];

                if (previousPatch is not null)
                {
                    touched.Add(new KeyValuePair<string, JsonObject>(configId, previousPatch));
                }

                await ApplyActivePresetsToRuntimeAsync(touched);
            }

            return preset;
        }
        finally
        {
            _presetChangeGate.Release();
        }
    }

    /// <summary>
    ///     Turn a preset on or off for the running server and every later start
    /// </summary>
    /// <param name="presetId">Preset to change</param>
    /// <param name="active">True to turn it on with the highest priority</param>
    public async Task SetPresetActiveAsync(string presetId, bool active)
    {
        await _presetChangeGate.WaitAsync();

        try
        {
            var preset = GetPreset(presetId) ?? throw new InvalidOperationException("This preset no longer exists.");

            lock (_presetLock)
            {
                _activePresetIds.Remove(presetId);

                if (active)
                {
                    _activePresetIds.Add(presetId);
                }

                ConfigPresetStore.WriteActiveIds(_activePresetIds);
            }

            await ApplyActivePresetsToRuntimeAsync(preset.Configs);
        }
        finally
        {
            _presetChangeGate.Release();
        }
    }

    /// <summary>
    ///     Delete a preset, restoring the runtime values it changed when it was active
    /// </summary>
    /// <param name="presetId">Preset to delete</param>
    /// <returns>False when the preset does not exist</returns>
    public async Task<bool> DeletePresetAsync(string presetId)
    {
        await _presetChangeGate.WaitAsync();

        try
        {
            var preset = GetPreset(presetId);

            if (preset is null)
            {
                return false;
            }

            bool wasActive;

            lock (_presetLock)
            {
                _presets.Remove(presetId);
                _driftByPresetId.Remove(presetId);
                wasActive = _activePresetIds.Remove(presetId);

                if (wasActive)
                {
                    ConfigPresetStore.WriteActiveIds(_activePresetIds);
                }
            }

            ConfigPresetStore.Delete(preset);

            if (wasActive)
            {
                await ApplyActivePresetsToRuntimeAsync(preset.Configs);
            }

            return true;
        }
        finally
        {
            _presetChangeGate.Release();
        }
    }

    /// <summary>
    ///     Get the presets that are turned on
    /// </summary>
    /// <returns>Preset ids, lowest priority first</returns>
    public IReadOnlyList<string> GetActivePresetIds()
    {
        lock (_presetLock)
        {
            return _activePresetIds.ToList();
        }
    }

    /// <summary>
    ///     Swap an active preset with its neighbour in the priority order. Later presets win where two set the same key
    /// </summary>
    /// <param name="presetId">Active preset to move</param>
    /// <param name="offset">1 raises the priority, -1 lowers it</param>
    public async Task MoveActivePresetAsync(string presetId, int offset)
    {
        await _presetChangeGate.WaitAsync();

        try
        {
            ConfigPreset moved;
            ConfigPreset swapped;

            lock (_presetLock)
            {
                var index = _activePresetIds.IndexOf(presetId);
                var targetIndex = index + offset;

                if (index < 0 || targetIndex < 0 || targetIndex >= _activePresetIds.Count)
                {
                    return;
                }

                var swappedId = _activePresetIds[targetIndex];
                _activePresetIds[targetIndex] = presetId;
                _activePresetIds[index] = swappedId;
                ConfigPresetStore.WriteActiveIds(_activePresetIds);

                moved = _presets[presetId];
                swapped = _presets[swappedId];
            }

            await ApplyActivePresetsToRuntimeAsync(moved.Configs.Concat(swapped.Configs));
        }
        finally
        {
            _presetChangeGate.Release();
        }
    }

    public async Task<ConfigPreset> RenamePresetAsync(string presetId, string name)
    {
        var trimmedName = name.Trim();

        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            throw new InvalidOperationException("Enter a name for the preset.");
        }

        await _presetChangeGate.WaitAsync();

        try
        {
            var preset = GetPreset(presetId) ?? throw new InvalidOperationException("This preset no longer exists.");

            if (
                GetPresets()
                    .Any(other => other.Id != presetId && string.Equals(other.Name, trimmedName, StringComparison.OrdinalIgnoreCase))
            )
            {
                throw new InvalidOperationException($"You already have a preset named {trimmedName}.");
            }

            var renamed = ConfigPresetStore.Write(preset with { Name = trimmedName, UpdatedAt = DateTimeOffset.Now });

            lock (_presetLock)
            {
                _presets[renamed.Id] = renamed;
            }

            return renamed;
        }
        finally
        {
            _presetChangeGate.Release();
        }
    }

    /// <summary>
    ///     Copy a preset under a new name. The copy starts inactive
    /// </summary>
    /// <param name="presetId">Preset to copy</param>
    /// <returns>The stored copy</returns>
    public async Task<ConfigPreset> DuplicatePresetAsync(string presetId)
    {
        await _presetChangeGate.WaitAsync();

        try
        {
            var preset = GetPreset(presetId) ?? throw new InvalidOperationException("This preset no longer exists.");
            var drift = GetPresetDrift(presetId).ToList();
            var now = DateTimeOffset.Now;

            var copy = ConfigPresetStore.Write(
                new ConfigPreset
                {
                    Id = new MongoId().ToString(),
                    Name = GetUniquePresetName($"{preset.Name} copy"),
                    Configs = CloneObjects(preset.Configs),
                    Baselines = CloneObjects(preset.Baselines),
                    CreatedAt = now,
                    UpdatedAt = now,
                }
            );

            lock (_presetLock)
            {
                _presets[copy.Id] = copy;
                _driftByPresetId[copy.Id] = drift;
            }

            return copy;
        }
        finally
        {
            _presetChangeGate.Release();
        }
    }

    /// <summary>
    ///     Remove one key from a preset, restoring its runtime value when the preset is active
    /// </summary>
    /// <param name="presetId">Preset to change</param>
    /// <param name="configId">Config the key belongs to</param>
    /// <param name="path">Key path segments</param>
    public async Task RemovePresetKeyAsync(string presetId, string configId, IReadOnlyList<string> path)
    {
        var defaults = await LoadDefaultsAsync();

        await _presetChangeGate.WaitAsync();

        try
        {
            var preset = GetPreset(presetId) ?? throw new InvalidOperationException("This preset no longer exists.");

            if (!preset.Configs.ContainsKey(configId))
            {
                return;
            }

            var configs = CloneObjects(preset.Configs);
            var baselines = CloneObjects(preset.Baselines);
            RemovePath(configs[configId], path);

            if (baselines.TryGetValue(configId, out var baseline))
            {
                RemovePath(baseline, path);
            }

            if (configs[configId].Count == 0)
            {
                configs.Remove(configId);
                baselines.Remove(configId);
            }

            var updated = ConfigPresetStore.Write(preset with { Configs = configs, Baselines = baselines, UpdatedAt = DateTimeOffset.Now });
            var drift = FindDrift(updated, defaults);

            lock (_presetLock)
            {
                _presets[updated.Id] = updated;
                _driftByPresetId[updated.Id] = drift;
            }

            if (IsPresetActive(presetId))
            {
                await ApplyActivePresetsToRuntimeAsync([new KeyValuePair<string, JsonObject>(configId, BuildPathPatch(path))]);
            }
        }
        finally
        {
            _presetChangeGate.Release();
        }
    }

    /// <summary>
    ///     Get a preset's JSON for sharing
    /// </summary>
    /// <param name="presetId">Preset to export</param>
    /// <returns>JSON in the format of the preset files</returns>
    public string ExportPreset(string presetId)
    {
        return ConfigPresetStore.Serialize(GetPreset(presetId) ?? throw new InvalidOperationException("This preset no longer exists."));
    }

    /// <summary>
    ///     Import a shared preset under a new id. The import starts inactive
    /// </summary>
    /// <param name="json">Preset file contents, either patches or full config snapshots</param>
    /// <returns>The stored preset</returns>
    public async Task<ConfigPreset> ImportPresetAsync(string json)
    {
        var defaults = await LoadDefaultsAsync();

        if (ConfigPresetStore.Parse(json) is not JsonObject root)
        {
            throw new InvalidOperationException("This file is not a preset.");
        }

        ConfigPreset imported;

        if (root.ContainsKey("version"))
        {
            imported =
                ConfigPresetStore.Deserialize(root)
                ?? throw new InvalidOperationException("The SIC can't read this preset. It may be from another SPT version.");
        }
        else
        {
            using var document = JsonDocument.Parse(root.ToJsonString());
            imported = MigrateLegacyPreset(document.RootElement, defaults);
        }

        Dictionary<string, JsonObject> configs = [];
        Dictionary<string, JsonObject> baselines = [];

        foreach (var (configId, patch) in imported.Configs)
        {
            if (!defaults.TryGetValue(configId, out var configDefaults))
            {
                _logger.LogWarning(
                    "Imported config preset {PresetName} changes unknown config {ConfigId}, skipping it",
                    imported.Name,
                    configId
                );
                continue;
            }

            var descriptor = configDefaults.Descriptor;
            // Keeping the imported baseline makes defaults that differ on this server show up as drift
            var baseline = imported.Baselines.GetValueOrDefault(configId) ?? JsonMergePatch.Select(configDefaults.Values, patch);
            _ = DeserializeConfig(JsonMergePatch.Apply(configDefaults.Values.DeepClone(), patch)!.ToJsonString(), descriptor.RuntimeType);

            configs[descriptor.Id] = patch;
            baselines[descriptor.Id] = baseline;
        }

        if (configs.Count == 0)
        {
            throw new InvalidOperationException("This preset doesn't change any config on this server.");
        }

        await _presetChangeGate.WaitAsync();

        try
        {
            var now = DateTimeOffset.Now;
            var preset = ConfigPresetStore.Write(
                new ConfigPreset
                {
                    Id = new MongoId().ToString(),
                    Name = GetUniquePresetName(imported.Name),
                    Configs = configs,
                    Baselines = baselines,
                    CreatedAt = imported.CreatedAt == default ? now : imported.CreatedAt,
                    UpdatedAt = now,
                }
            );
            var drift = FindDrift(preset, defaults);

            lock (_presetLock)
            {
                _presets[preset.Id] = preset;
                _driftByPresetId[preset.Id] = drift;
            }

            return preset;
        }
        finally
        {
            _presetChangeGate.Release();
        }
    }

    /// <summary>
    ///     Get every key a preset sets, with the disk value it replaces
    /// </summary>
    /// <param name="presetId">Preset to read</param>
    /// <returns>One entry per key, empty when the preset is unknown</returns>
    public async Task<IReadOnlyList<ConfigPresetEntry>> GetPresetEntriesAsync(string presetId)
    {
        var preset = GetPreset(presetId);

        if (preset is null)
        {
            return [];
        }

        var defaults = await LoadDefaultsAsync();
        List<ConfigPresetEntry> entries = [];

        foreach (var (configId, patch) in preset.Configs.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            AddEntries(entries, configId, patch, defaults.GetValueOrDefault(configId)?.Values, []);
        }

        return entries;
    }

    /// <summary>
    ///     Get the keys edited since the editor was loaded
    /// </summary>
    /// <param name="configId">Config being edited</param>
    /// <param name="originJson">Editor JSON as it was loaded</param>
    /// <param name="editedJson">Editor JSON now</param>
    /// <returns>One entry per changed key</returns>
    public IReadOnlyList<ConfigPresetEntry> GetPendingChanges(string configId, string originJson, string editedJson)
    {
        var runtimeType = GetConfigDescriptor(configId).RuntimeType;
        var origin = ToComparableObject(DeserializeConfig(originJson, runtimeType), runtimeType);
        var edited = ToComparableObject(DeserializeConfig(editedJson, runtimeType), runtimeType);
        List<ConfigPresetEntry> entries = [];

        AddEntries(entries, configId, JsonMergePatch.Create(origin, edited), origin, []);

        return entries;
    }

    public string GetConfigDisplayName(string configId)
    {
        return GetConfigDescriptors()
                .FirstOrDefault(descriptor => string.Equals(descriptor.Id, configId, StringComparison.OrdinalIgnoreCase))
                ?.DisplayName
            ?? configId;
    }

    private static void AddEntries(
        List<ConfigPresetEntry> entries,
        string configId,
        JsonObject patch,
        JsonNode? previous,
        List<string> path
    )
    {
        foreach (var (key, value) in patch)
        {
            List<string> childPath = [.. path, key];
            JsonNode? previousValue = null;
            (previous as JsonObject)?.TryGetPropertyValue(key, out previousValue);

            if (value is JsonObject valueObject && valueObject.Count > 0 && previousValue is JsonObject)
            {
                AddEntries(entries, configId, valueObject, previousValue, childPath);
                continue;
            }

            entries.Add(new ConfigPresetEntry(configId, childPath, value?.DeepClone(), previousValue?.DeepClone()));
        }
    }

    private string GetUniquePresetName(string name)
    {
        var existingNames = GetPresets().Select(preset => preset.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var uniqueName = name;

        for (var suffix = 2; existingNames.Contains(uniqueName); suffix++)
        {
            uniqueName = $"{name} {suffix}";
        }

        return uniqueName;
    }

    private static Dictionary<string, JsonObject> CloneObjects(Dictionary<string, JsonObject> objects)
    {
        return objects.ToDictionary(entry => entry.Key, entry => entry.Value.DeepClone().AsObject());
    }

    private static JsonObject BuildPathPatch(IReadOnlyList<string> path)
    {
        JsonObject root = [];
        var current = root;

        for (var index = 0; index < path.Count - 1; index++)
        {
            JsonObject child = [];
            current[path[index]] = child;
            current = child;
        }

        current[path[^1]] = null;
        return root;
    }

    // Only the touched paths are written, so other values changed while the server runs stay as they are
    private async Task ApplyActivePresetsToRuntimeAsync(IEnumerable<KeyValuePair<string, JsonObject>> touchedPatches)
    {
        var defaults = await LoadDefaultsAsync();
        Dictionary<string, JsonObject> desiredById = [];
        Dictionary<string, JsonObject> runtimeById = [];

        foreach (var (configId, touchedPatch) in touchedPatches)
        {
            // Presets can name configs of mods that are gone or stopped using presets
            if (!defaults.TryGetValue(configId, out var configDefaults))
            {
                continue;
            }

            var descriptor = configDefaults.Descriptor;

            if (!desiredById.TryGetValue(configId, out var desired))
            {
                desired = BuildPresetBase(configDefaults, null);
                desiredById[configId] = desired;
                runtimeById[configId] = ToJsonObject(GetRuntimeConfig(descriptor), descriptor.RuntimeType);
                RememberFilelessConfig(descriptor, runtimeById[configId]);
            }

            JsonMergePatch.Apply(runtimeById[configId], JsonMergePatch.Select(desired, touchedPatch));
        }

        Dictionary<string, string> runtimeJsonById = [];

        foreach (var (configId, runtime) in runtimeById)
        {
            var descriptor = defaults[configId].Descriptor;
            var runtimeJson = runtime.ToJsonString();
            _ = DeserializeConfig(runtimeJson, descriptor.RuntimeType);

            // Applying runs the mod's own callback, so configs that already hold the values are skipped
            if (!JsonNode.DeepEquals(runtime, ToJsonObject(GetRuntimeConfig(descriptor), descriptor.RuntimeType)))
            {
                runtimeJsonById[configId] = runtimeJson;
            }
        }

        // Applying starts once every config has validated, so a bad value cannot leave a preset half applied
        foreach (var (configId, runtimeJson) in runtimeJsonById)
        {
            await ApplyToRuntimeAsync(configId, runtimeJson);
        }
    }

    private void ApplyPresetsToModConfig(ConfigEditorDescriptor descriptor, IReadOnlyList<ConfigPreset> activePresets)
    {
        if (!descriptor.SupportsPresets)
        {
            return;
        }

        JsonObject? values = null;

        foreach (var preset in activePresets)
        {
            if (preset.Configs.TryGetValue(descriptor.Id, out var patch))
            {
                values ??= ToJsonObject(GetRuntimeConfig(descriptor), descriptor.RuntimeType);
                RememberFilelessConfig(descriptor, values);
                JsonMergePatch.Apply(values, patch);
            }
        }

        if (values is not null)
        {
            CopyWritableProperties(
                DeserializeConfig(values.ToJsonString(), descriptor.RuntimeType),
                GetRuntimeConfig(descriptor),
                descriptor.RuntimeType
            );
        }
    }

    private void RememberFilelessConfig(ConfigEditorDescriptor descriptor, JsonObject values)
    {
        if (descriptor.Registration is not null && !HasDiskSource(descriptor))
        {
            _filelessModConfigs.TryAdd(descriptor.Id, values.DeepClone().AsObject());
        }
    }

    // This has to run before the SIC changes a config, or that change would be taken for a mod's
    private void CaptureModChanges(Dictionary<string, ConfigDefaults> defaults)
    {
        foreach (var (configId, configDefaults) in defaults)
        {
            var runtimeType = configDefaults.Descriptor.RuntimeType;

            if (configDefaults.Descriptor.ConfigType is null || _serviceProvider.GetService(runtimeType) is not object runtimeConfig)
            {
                continue;
            }

            var loaded = BuildPresetBase(configDefaults, null);

            try
            {
                // Round trip through the config type, so values the server formats differently do not count as changes
                loaded = ToJsonObject(DeserializeConfig(loaded.ToJsonString(), runtimeType), runtimeType);
            }
            catch (JsonException)
            {
                // Startup skips patches that do not fit
                loaded = configDefaults.Values;
            }

            var changes = JsonMergePatch.Create(loaded, ToJsonObject(runtimeConfig, runtimeType));

            if (changes.Count > 0)
            {
                _modChangesByConfigId[configId] = changes;
            }
        }
    }

    private async Task<Dictionary<string, ConfigDefaults>> LoadDefaultsAsync()
    {
        var diskConfigs = await ConfigLoader.Initialize(applyPresets: false);
        Dictionary<string, ConfigDefaults> defaults = new(StringComparer.OrdinalIgnoreCase);

        foreach (var descriptor in GetConfigDescriptors())
        {
            if (descriptor.ConfigType is not null)
            {
                if (diskConfigs.TryGetValue(descriptor.RuntimeType, out var diskConfig))
                {
                    defaults[descriptor.Id] = new ConfigDefaults(descriptor, ToJsonObject(diskConfig, descriptor.RuntimeType));
                }

                continue;
            }

            if (!descriptor.SupportsPresets)
            {
                continue;
            }

            try
            {
                var values = ToJsonObject(await LoadModConfigAsync(descriptor, CancellationToken.None), descriptor.RuntimeType);
                defaults[descriptor.Id] = new ConfigDefaults(descriptor, values);
            }
            catch (Exception exception)
            {
                _logger.LogWarning("Config {ConfigId} could not be loaded for presets: {Message}", descriptor.Id, exception.Message);
            }
        }

        return defaults;
    }

    private static ConfigDefaults GetPresetDefaults(Dictionary<string, ConfigDefaults> defaults, string configId)
    {
        return defaults.GetValueOrDefault(configId) ?? throw new InvalidOperationException($"Presets cannot hold config {configId}.");
    }

    private static List<ConfigPresetDrift> FindDrift(ConfigPreset preset, Dictionary<string, ConfigDefaults> defaults)
    {
        List<ConfigPresetDrift> drift = [];

        foreach (var (configId, patch) in preset.Configs)
        {
            if (preset.Baselines.TryGetValue(configId, out var baseline) && defaults.TryGetValue(configId, out var configDefaults))
            {
                drift.AddRange(ConfigPresetDrift.Find(configId, configDefaults.Values, patch, baseline));
            }
        }

        return drift;
    }

    private JsonObject BuildPresetBase(ConfigDefaults configDefaults, string? excludedPresetId)
    {
        var configId = configDefaults.Descriptor.Id;
        var presetBase = configDefaults.Values.DeepClone().AsObject();

        if (_modChangesByConfigId.TryGetValue(configId, out var modChanges))
        {
            JsonMergePatch.Apply(presetBase, modChanges);
        }

        lock (_presetLock)
        {
            foreach (var presetId in _activePresetIds)
            {
                if (presetId != excludedPresetId && _presets[presetId].Configs.TryGetValue(configId, out var patch))
                {
                    JsonMergePatch.Apply(presetBase, patch);
                }
            }
        }

        return presetBase;
    }

    // Legacy presets are full snapshots that also hold mod changes and older defaults, so they stay inactive until reviewed
    private void MigrateLegacyPresets(Dictionary<string, ConfigDefaults> defaults)
    {
        var legacyFiles = ConfigPresetStore.GetPresetFiles().Where(IsLegacyPresetFile).ToList();

        foreach (var file in legacyFiles)
        {
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(file));
                var preset = MigrateLegacyPreset(document.RootElement, defaults);

                ConfigPresetStore.ArchiveLegacyFile(file);
                ConfigPresetStore.Write(preset);

                _logger.LogWarning(
                    "Migrated config preset {PresetName}, it changes {ConfigCount} configs. The original is in user/config-presets/legacy",
                    preset.Name,
                    preset.Configs.Count
                );
            }
            catch (Exception exception)
                when (exception is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or IOException)
            {
                _logger.LogWarning("Config preset {File} could not be migrated: {Message}", file, exception.Message);
            }
        }
    }

    private bool IsLegacyPresetFile(string file)
    {
        try
        {
            return ConfigPresetStore.IsLegacyFile(file);
        }
        catch (Exception exception) when (exception is JsonException or IOException)
        {
            _logger.LogWarning("Config preset {File} could not be read: {Message}", file, exception.Message);
            return false;
        }
    }

    private ConfigPreset MigrateLegacyPreset(JsonElement root, Dictionary<string, ConfigDefaults> defaults)
    {
        var id = root.GetProperty("Id").GetString();
        var name = root.GetProperty("Name").GetString();

        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidOperationException("Preset has no id or name.");
        }

        Dictionary<string, JsonObject> configs = [];
        Dictionary<string, JsonObject> baselines = [];

        foreach (var (configId, snapshotJson) in ReadLegacyPresetConfigs(root))
        {
            // Mod configs that do not use presets save to disk on their own
            if (!defaults.TryGetValue(configId, out var configDefaults))
            {
                continue;
            }

            try
            {
                var diskNode = configDefaults.Values;
                var descriptor = configDefaults.Descriptor;

                // Keys missing from the snapshot are newer than the preset, so they are not treated as removals
                var patch = JsonMergePatch.Create(diskNode, JsonNode.Parse(snapshotJson)!.AsObject(), includeRemovals: false);

                if (patch.Count > 0)
                {
                    // The snapshot's own defaults are unknown, so drift is measured from the disk config at migration
                    var baseline = JsonMergePatch.Select(diskNode, patch);
                    _ = DeserializeConfig(JsonMergePatch.Apply(diskNode.DeepClone(), patch)!.ToJsonString(), descriptor.RuntimeType);
                    configs[descriptor.Id] = patch;
                    baselines[descriptor.Id] = baseline;
                }
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException)
            {
                _logger.LogWarning(
                    "Config preset {PresetName} lost its {ConfigId} changes in migration: {Message}",
                    name,
                    configId,
                    exception.Message
                );
            }
        }

        return new ConfigPreset
        {
            Id = id,
            Name = name,
            Configs = configs,
            Baselines = baselines,
            CreatedAt = ReadLegacyDate(root, "CreatedAt"),
            UpdatedAt = ReadLegacyDate(root, "UpdatedAt"),
        };
    }

    private static DateTimeOffset ReadLegacyDate(JsonElement root, string propertyName)
    {
        return root.TryGetProperty(propertyName, out var dateElement) && dateElement.TryGetDateTimeOffset(out var date)
            ? date
            : DateTimeOffset.Now;
    }

    private static IReadOnlyDictionary<string, string> ReadLegacyPresetConfigs(JsonElement root)
    {
        Dictionary<string, string> configJsonById = [];

        if (root.TryGetProperty("Configs", out var configsElement) && configsElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var savedConfig in configsElement.EnumerateObject())
            {
                configJsonById[savedConfig.Name] = savedConfig.Value.GetRawText();
            }

            return configJsonById;
        }

        var configId = root.GetProperty("ConfigId").GetString();
        var configElement = root.TryGetProperty("Config", out var configProperty) ? configProperty : root.GetProperty("Json");
        var configJson = configElement.ValueKind == JsonValueKind.String ? configElement.GetString() : configElement.GetRawText();

        if (!string.IsNullOrWhiteSpace(configId) && !string.IsNullOrWhiteSpace(configJson))
        {
            configJsonById[configId] = configJson;
        }

        return configJsonById;
    }

    private static void RemovePath(JsonObject root, IReadOnlyList<string> path)
    {
        if (path.Count == 1)
        {
            root.Remove(path[0]);
            return;
        }

        if (path.Count == 0 || root[path[0]] is not JsonObject child)
        {
            return;
        }

        RemovePath(child, path.Skip(1).ToList());

        if (child.Count == 0)
        {
            root.Remove(path[0]);
        }
    }

    // Mod configs can be a list at the root. Keying the items by index lets a merge patch compare them one by one
    private JsonObject ToComparableObject(object config, Type runtimeType)
    {
        if (JsonNode.Parse(Serialize(config, runtimeType)) is not JsonArray list)
        {
            return ToJsonObject(config, runtimeType);
        }

        JsonObject itemsByIndex = [];
        for (var index = 0; index < list.Count; index++)
        {
            itemsByIndex[index.ToString(CultureInfo.InvariantCulture)] = list[index]?.DeepClone();
        }

        return itemsByIndex;
    }

    private JsonObject ToJsonObject(object config, Type runtimeType)
    {
        return JsonNode.Parse(Serialize(config, runtimeType))?.AsObject()
            ?? throw new InvalidOperationException($"Config {runtimeType.Name} did not serialize to an object.");
    }

    private IReadOnlyList<ConfigEditorDescriptor> GetConfigDescriptors()
    {
        var descriptors = Enum.GetValues<ConfigTypes>()
            .Select(configType =>
            {
                var runtimeType = configType.GetConfigType();
                return new ConfigEditorDescriptor(
                    configType.ToString(),
                    GetDisplayName(configType),
                    Path.GetFileName(GetConfigFilePath(configType)),
                    runtimeType,
                    configType,
                    null,
                    GetIgnoredSectionPaths(configType)
                );
            })
            .ToList();

        foreach (var provider in _configProviders)
        {
            foreach (var registration in provider.GetConfigs())
            {
                descriptors.Add(BuildRegisteredDescriptor(registration));
            }
        }

        var duplicate = descriptors
            .GroupBy(descriptor => descriptor.Id, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);

        if (duplicate is not null)
        {
            throw new InvalidOperationException($"Duplicate config editor id registered: {duplicate.Key}");
        }

        return descriptors;
    }

    private ConfigEditorDescriptor GetConfigDescriptor(string configId)
    {
        return GetConfigDescriptors()
                .FirstOrDefault(descriptor => string.Equals(descriptor.Id, configId, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Unknown config id: {configId}");
    }

    private static ConfigEditorDescriptor BuildRegisteredDescriptor(ConfigEditorConfigRegistration registration)
    {
        if (string.IsNullOrWhiteSpace(registration.Id))
        {
            throw new InvalidOperationException("Registered config editor config must have an id.");
        }

        if (string.IsNullOrWhiteSpace(registration.DisplayName))
        {
            throw new InvalidOperationException($"Registered config editor config {registration.Id} must have a display name.");
        }

        var runtimeType = registration.RuntimeType ?? registration.RuntimeConfig.GetType();

        if (!runtimeType.IsAssignableFrom(registration.RuntimeConfig.GetType()))
        {
            throw new InvalidOperationException(
                $"Registered config editor config {registration.Id} has runtime type {runtimeType.Name} "
                    + $"but runtime config is {registration.RuntimeConfig.GetType().Name}."
            );
        }

        return new ConfigEditorDescriptor(
            registration.Id.Trim(),
            registration.DisplayName.Trim(),
            GetRegisteredFileName(registration),
            runtimeType,
            null,
            registration,
            NormalizeJsonPaths(registration.IgnoredSectionPaths)
        );
    }

    private static string GetRegisteredFileName(ConfigEditorConfigRegistration registration)
    {
        if (!string.IsNullOrWhiteSpace(registration.FileName))
        {
            return registration.FileName;
        }

        if (!string.IsNullOrWhiteSpace(registration.FilePath))
        {
            return Path.GetFileName(registration.FilePath);
        }

        return "Runtime service";
    }

    private async Task<ConfigEditorConfigSummary> BuildSummaryAsync(
        ConfigEditorDescriptor descriptor,
        IReadOnlyDictionary<Type, BaseConfig>? cleanConfigs
    )
    {
        var runtimeType = descriptor.RuntimeType;
        var runtimeConfig = GetRuntimeConfig(descriptor);
        var cleanConfig = await GetCleanConfigAsync(descriptor, cleanConfigs);
        var runtimeJson = Serialize(runtimeConfig, runtimeType);
        var cleanJson = Serialize(cleanConfig, runtimeType);

        return new ConfigEditorConfigSummary(
            descriptor.Id,
            descriptor.DisplayName,
            descriptor.FileName,
            descriptor.ConfigType,
            runtimeType,
            DiffersOutsideIgnoredPaths(runtimeJson, cleanJson, descriptor.IgnoredSectionPaths),
            descriptor.Registration is not null
        )
        {
            SupportsPresets = descriptor.SupportsPresets,
        };
    }

    // Ignored paths hold values set at startup, such as serverStartTime, so they would flag every config that has them
    private static bool DiffersOutsideIgnoredPaths(string runtimeJson, string cleanJson, IReadOnlySet<string> ignoredPaths)
    {
        if (string.Equals(runtimeJson, cleanJson, StringComparison.Ordinal))
        {
            return false;
        }

        var runtimeNode = JsonNode.Parse(runtimeJson);
        var cleanNode = JsonNode.Parse(cleanJson);

        foreach (var ignoredPath in ignoredPaths)
        {
            var segments = ignoredPath.Split('/', StringSplitOptions.RemoveEmptyEntries);

            if (segments.Length > 0 && runtimeNode is JsonObject runtimeObject && cleanNode is JsonObject cleanObject)
            {
                RemovePath(runtimeObject, segments);
                RemovePath(cleanObject, segments);
            }
        }

        return !JsonNode.DeepEquals(runtimeNode, cleanNode);
    }

    private object GetRuntimeConfig(ConfigEditorDescriptor descriptor)
    {
        if (descriptor.Registration is not null)
        {
            return descriptor.Registration.RuntimeConfig;
        }

        return _serviceProvider.GetRequiredService(descriptor.RuntimeType);
    }

    private async Task<object> GetCleanConfigAsync(
        ConfigEditorDescriptor descriptor,
        IReadOnlyDictionary<Type, BaseConfig>? cleanConfigs,
        CancellationToken cancellationToken = default
    )
    {
        if (descriptor.ConfigType is not null)
        {
            if (cleanConfigs is null)
            {
                cleanConfigs = await ConfigLoader.Initialize(applyPresets: true);
            }

            if (!cleanConfigs.TryGetValue(descriptor.RuntimeType, out var cleanConfig))
            {
                throw new InvalidOperationException($"No clean disk config was loaded for {descriptor.RuntimeType.Name}.");
            }

            return cleanConfig;
        }

        var modConfig = await LoadModConfigAsync(descriptor, cancellationToken);

        if (!descriptor.SupportsPresets)
        {
            return modConfig;
        }

        var values = BuildPresetBase(new ConfigDefaults(descriptor, ToJsonObject(modConfig, descriptor.RuntimeType)), null);
        return DeserializeConfig(values.ToJsonString(), descriptor.RuntimeType);
    }

    private static bool HasDiskSource(ConfigEditorDescriptor descriptor)
    {
        return descriptor.Registration?.LoadFromDiskAsync is not null || File.Exists(descriptor.Registration?.FilePath);
    }

    private async Task<object> LoadModConfigAsync(ConfigEditorDescriptor descriptor, CancellationToken cancellationToken)
    {
        if (descriptor.Registration is null)
        {
            throw new InvalidOperationException($"Config {descriptor.Id} does not have a registered loader.");
        }

        if (_filelessModConfigs.TryGetValue(descriptor.Id, out var valuesBeforePresets))
        {
            return DeserializeConfig(valuesBeforePresets.ToJsonString(), descriptor.RuntimeType);
        }

        if (descriptor.Registration.LoadFromDiskAsync is not null)
        {
            var cleanConfig = await descriptor.Registration.LoadFromDiskAsync(cancellationToken);

            if (cleanConfig is null)
            {
                throw new InvalidOperationException($"Registered config {descriptor.DisplayName} did not load from disk.");
            }

            return cleanConfig;
        }

        if (!string.IsNullOrWhiteSpace(descriptor.Registration.FilePath) && File.Exists(descriptor.Registration.FilePath))
        {
            var cleanConfig = await _jsonUtil.DeserializeFromFileAsync(descriptor.Registration.FilePath, descriptor.RuntimeType);

            if (cleanConfig is null)
            {
                throw new InvalidOperationException($"Registered config {descriptor.DisplayName} did not deserialize from disk.");
            }

            return cleanConfig;
        }

        return CloneConfig(GetRuntimeConfig(descriptor), descriptor.RuntimeType);
    }

    private string Serialize(object config, Type runtimeType)
    {
        return _jsonUtil.Serialize(config, runtimeType, true) ?? string.Empty;
    }

    private object DeserializeConfig(string json, Type runtimeType)
    {
        var deserialized = _jsonUtil.Deserialize(json, runtimeType);

        if (deserialized is null)
        {
            throw new InvalidOperationException($"Config JSON did not deserialize into {runtimeType.Name}.");
        }

        return deserialized;
    }

    private object CloneConfig(object config, Type runtimeType)
    {
        return DeserializeConfig(Serialize(config, runtimeType), runtimeType);
    }

    private async Task SaveConfigAsync(ConfigEditorDescriptor descriptor, object config, CancellationToken cancellationToken)
    {
        if (descriptor.Registration?.SaveToDiskAsync is not null)
        {
            await descriptor.Registration.SaveToDiskAsync(config, cancellationToken);
            return;
        }

        var filePath = descriptor.Registration?.FilePath ?? GetConfigFilePath(descriptor.ConfigType!.Value);

        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new InvalidOperationException($"Config {descriptor.DisplayName} does not have a disk save target.");
        }

        var directory = Path.GetDirectoryName(filePath);

        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await File.WriteAllTextAsync(filePath, Serialize(config, descriptor.RuntimeType), cancellationToken);
    }

    private static IReadOnlyDictionary<string, bool> BuildAddableObjectPaths(string runtimeJson, string cleanJson, Type runtimeType)
    {
        Dictionary<string, bool> addableObjectPaths = [];

        AddObjectPaths(addableObjectPaths, JsonNode.Parse(runtimeJson), runtimeType, string.Empty);
        AddObjectPaths(addableObjectPaths, JsonNode.Parse(cleanJson), runtimeType, string.Empty);

        return addableObjectPaths;
    }

    private static IReadOnlySet<string> GetIgnoredSectionPaths(ConfigTypes configType)
    {
        HashSet<string> ignoredPaths = [];

        foreach (var ignoredPath in _ignoredStructuredEditorSectionPaths)
        {
            ignoredPaths.Add(NormalizeJsonPath(ignoredPath));
        }

        if (_ignoredStructuredEditorSectionPathsByConfig.TryGetValue(configType, out var configIgnoredPaths))
        {
            foreach (var ignoredPath in configIgnoredPaths)
            {
                ignoredPaths.Add(NormalizeJsonPath(ignoredPath));
            }
        }

        return ignoredPaths;
    }

    private static void AddObjectPaths(IDictionary<string, bool> addableObjectPaths, JsonNode? node, Type? type, string path)
    {
        if (node is JsonObject jsonObject)
        {
            var objectType = UnwrapNullableType(type);

            if (TryGetListOrItemType(objectType, out var listOrItemType))
            {
                objectType = UnwrapNullableType(listOrItemType);
            }

            var allowAddProperties = !IsConcreteObjectType(objectType);

            if (addableObjectPaths.TryGetValue(path, out var existingAllowAddProperties))
            {
                addableObjectPaths[path] = existingAllowAddProperties && allowAddProperties;
            }
            else
            {
                addableObjectPaths[path] = allowAddProperties;
            }

            if (TryGetDictionaryValueType(objectType, out var dictionaryValueType))
            {
                foreach (var property in jsonObject)
                {
                    AddObjectPaths(addableObjectPaths, property.Value, dictionaryValueType, AppendJsonPath(path, property.Key));
                }

                return;
            }

            if (TryGetDictionaryOrListValueType(objectType, out dictionaryValueType))
            {
                foreach (var property in jsonObject)
                {
                    AddObjectPaths(addableObjectPaths, property.Value, dictionaryValueType, AppendJsonPath(path, property.Key));
                }

                return;
            }

            foreach (var property in GetSerializableProperties(objectType))
            {
                var propertyName = GetJsonPropertyName(property);

                if (jsonObject.TryGetPropertyValue(propertyName, out var propertyValue))
                {
                    AddObjectPaths(addableObjectPaths, propertyValue, property.PropertyType, AppendJsonPath(path, propertyName));
                }
            }

            return;
        }

        if (node is JsonArray jsonArray && TryGetElementType(type, out var elementType))
        {
            for (var index = 0; index < jsonArray.Count; index++)
            {
                AddObjectPaths(
                    addableObjectPaths,
                    jsonArray[index],
                    elementType,
                    AppendJsonPath(path, index.ToString(CultureInfo.InvariantCulture))
                );
            }
        }
    }

    private static IEnumerable<PropertyInfo> GetSerializableProperties(Type? type)
    {
        if (type is null)
        {
            return [];
        }

        return type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.GetIndexParameters().Length == 0 && property.GetCustomAttribute<JsonIgnoreAttribute>() is null);
    }

    private static string GetJsonPropertyName(PropertyInfo property)
    {
        return property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? property.Name;
    }

    private static bool IsConcreteObjectType(Type? type)
    {
        if (type is null || type == typeof(object) || type == typeof(JsonNode) || type == typeof(JsonObject))
        {
            return false;
        }

        return !TryGetDictionaryValueType(type, out _) && !TryGetDictionaryOrListValueType(type, out _) && !TryGetElementType(type, out _);
    }

    private static bool TryGetDictionaryValueType(Type? type, out Type valueType)
    {
        var dictionaryType = GetGenericInterfaceOrSelf(type, typeof(IDictionary<,>));

        if (dictionaryType is not null)
        {
            valueType = dictionaryType.GetGenericArguments()[1];
            return true;
        }

        valueType = typeof(object);
        return false;
    }

    private static bool TryGetDictionaryOrListValueType(Type? type, out Type valueType)
    {
        var dictionaryOrListType = GetGenericTypeOrSelf(type, "SPTarkov.Server.Core.Utils.Json.DictionaryOrList`2");

        if (dictionaryOrListType is not null)
        {
            valueType = dictionaryOrListType.GetGenericArguments()[1];
            return true;
        }

        valueType = typeof(object);
        return false;
    }

    private static bool TryGetListOrItemType(Type? type, out Type itemType)
    {
        var listOrItemType = GetGenericTypeOrSelf(type, "SPTarkov.Server.Core.Utils.Json.ListOrT`1");

        if (listOrItemType is not null)
        {
            itemType = listOrItemType.GetGenericArguments()[0];
            return true;
        }

        itemType = typeof(object);
        return false;
    }

    private static bool TryGetElementType(Type? type, out Type elementType)
    {
        type = UnwrapNullableType(type);

        if (type == typeof(string) || type is null)
        {
            elementType = typeof(object);
            return false;
        }

        if (type.IsArray)
        {
            elementType = type.GetElementType() ?? typeof(object);
            return true;
        }

        var enumerableType = GetGenericInterfaceOrSelf(type, typeof(IEnumerable<>));

        if (enumerableType is not null)
        {
            elementType = enumerableType.GetGenericArguments()[0];
            return true;
        }

        if (TryGetListOrItemType(type, out elementType))
        {
            return true;
        }

        if (TryGetDictionaryOrListValueType(type, out elementType))
        {
            return true;
        }

        elementType = typeof(object);
        return false;
    }

    private static Type? GetGenericInterfaceOrSelf(Type? type, Type genericTypeDefinition)
    {
        type = UnwrapNullableType(type);

        if (type is null)
        {
            return null;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == genericTypeDefinition)
        {
            return type;
        }

        return type.GetInterfaces()
            .FirstOrDefault(candidate => candidate.IsGenericType && candidate.GetGenericTypeDefinition() == genericTypeDefinition);
    }

    private static Type? GetGenericTypeOrSelf(Type? type, string genericTypeFullName)
    {
        type = UnwrapNullableType(type);

        if (type is null)
        {
            return null;
        }

        return type.IsGenericType && type.GetGenericTypeDefinition().FullName == genericTypeFullName ? type : null;
    }

    private static Type? UnwrapNullableType(Type? type)
    {
        return type is null ? null : Nullable.GetUnderlyingType(type) ?? type;
    }

    private static string AppendJsonPath(string path, string segment)
    {
        var escapedSegment = segment.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);
        return string.IsNullOrEmpty(path) ? $"/{escapedSegment}" : $"{path}/{escapedSegment}";
    }

    private static string NormalizeJsonPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path == "/")
        {
            return string.Empty;
        }

        return path.StartsWith("/", StringComparison.Ordinal) ? path : $"/{path}";
    }

    private static IReadOnlySet<string> NormalizeJsonPaths(IEnumerable<string> paths)
    {
        return paths.Select(NormalizeJsonPath).ToHashSet(StringComparer.Ordinal);
    }

    private static void CopyWritableProperties(object source, object destination, Type runtimeType)
    {
        foreach (var property in runtimeType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.CanRead || !property.CanWrite || property.GetIndexParameters().Length > 0)
            {
                continue;
            }

            property.SetValue(destination, property.GetValue(source));
        }
    }

    private static string GetConfigFilePath(ConfigTypes configType)
    {
        var fileName = configType.GetValue().Replace("spt-", string.Empty, StringComparison.Ordinal);
        return Path.Combine(_configDirectory, $"{fileName}.json");
    }

    private static string GetDisplayName(ConfigTypes configType)
    {
        return string.Join(
            " ",
            configType
                .ToString()
                .Split('_', StringSplitOptions.RemoveEmptyEntries)
                .Select(word => string.Concat(word[..1], word[1..].ToLowerInvariant()))
        );
    }

    private sealed record ConfigEditorDescriptor(
        string Id,
        string DisplayName,
        string FileName,
        Type RuntimeType,
        ConfigTypes? ConfigType,
        ConfigEditorConfigRegistration? Registration,
        IReadOnlySet<string> IgnoredSectionPaths
    )
    {
        // Presets patch by key, which a list does not have
        public bool SupportsPresets
        {
            get { return ConfigType is not null || (Registration?.UsePresets == true && !IsList(RuntimeType)); }
        }

        private static bool IsList(Type configType)
        {
            return typeof(IEnumerable).IsAssignableFrom(configType) && !typeof(IDictionary).IsAssignableFrom(configType);
        }
    }

    // Values are as on disk, without presets or mod changes
    private sealed record ConfigDefaults(ConfigEditorDescriptor Descriptor, JsonObject Values);
}
