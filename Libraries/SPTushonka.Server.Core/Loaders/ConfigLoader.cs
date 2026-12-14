using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Utils.Json;
using SPTarkov.Server.Core.Utils.Json.Converters;

namespace SPTarkov.Server.Core.Loaders;

public static class ConfigLoader
{
    private static readonly string _configPath = Path.Combine("SPT_Data", "configs");
    private static readonly HashSet<string> _acceptableFileExtensions = [".json", ".jsonc"];

    /// <summary>
    ///     Load every config from SPT_Data/configs with the active config presets applied
    /// </summary>
    /// <param name="logger">Logger for load errors</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Configs keyed by their type</returns>
    [Obsolete("Use Initialize(bool applyPresets, ILogger?, CancellationToken). This overload may be removed in a future version.")]
    public static Task<IReadOnlyDictionary<Type, BaseConfig>> Initialize(
        ILogger? logger = null,
        CancellationToken cancellationToken = default
    )
    {
        return Initialize(true, logger, cancellationToken);
    }

    /// <summary>
    ///     Load every config from SPT_Data/configs
    /// </summary>
    /// <param name="applyPresets">Apply the active config presets on top of the disk configs</param>
    /// <param name="logger">Logger for load errors</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Configs keyed by their type</returns>
    public static async Task<IReadOnlyDictionary<Type, BaseConfig>> Initialize(
        bool applyPresets,
        ILogger? logger = null,
        CancellationToken cancellationToken = default
    )
    {
        if (logger is not null && logger.IsEnabled(LogLevel.Debug))
        {
            logger.LogDebug("Importing configs...");
        }

        var options = new JsonSerializerOptions()
        {
            // This is required for JSONC support
            ReadCommentHandling = JsonCommentHandling.Skip,
            WriteIndented = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
#if DEBUG
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
#endif
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        var converters = new JsonConverter[]
        {
            new ListOrTConverterFactory(),
            new DictionaryOrListConverter(),
            new ProcessBaseTradeRequestDataConverter(),
            new StringToMongoIdConverter(),
            new EftEnumConverterFactory(),
            new EftListEnumConverterFactory(),
            new EnumerableConverterFactory(),
            new StringOrIntConverterFactory(),
            new FloatOrIrregularFloatArrayFactory(),
        };

        foreach (var converter in converters)
        {
            options.Converters.Add(converter);
        }

        Dictionary<Type, BaseConfig> configs = [];
        var files = new List<string>(Directory.GetFiles(_configPath, "*"));
        var presetState = applyPresets ? ConfigPresetStore.ReadStartupState(logger) : new ConfigPresetStartupState([], []);
        var activePresets = presetState.Active;

        foreach (var file in files)
        {
            if (!_acceptableFileExtensions.Contains(Path.GetExtension(file)))
            {
                continue;
            }

            var configTypeEntry = GetConfigTypeByFilename(file);

            if (configTypeEntry == null)
            {
                logger?.LogError($"Config file: {file} has no associated ConfigTypes entry. Skipping.");
                continue;
            }

            var configType = configTypeEntry.Value.GetConfigType();

            object? deserializedContent = null;

            try
            {
                if (File.Exists(file))
                {
                    await using FileStream fs = new(file, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 4096, useAsync: true);

                    deserializedContent = await JsonSerializer.DeserializeAsync(fs, configType, options, cancellationToken);
                }
            }
            catch (JsonException)
            {
                logger?.LogError("Config file: {fileName} failed to deserialize.", file);
                logger?.LogError("Server will not run until the: {fileName} config error mentioned above is fixed", file);
                throw;
            }

            if (deserializedContent == null)
            {
                logger?.LogError($"Config file: {file} is corrupt. Validate the file using a JSON validator.");
                throw new Exception($"Server will not run until the: {file} config error mentioned above is fixed");
            }

            var configId = configTypeEntry.Value.ToString();
            JsonObject? diskNode = null;

            foreach (var preset in activePresets)
            {
                if (!preset.Configs.TryGetValue(configId, out var patch))
                {
                    continue;
                }

                if (preset.Baselines.TryGetValue(configId, out var baseline))
                {
                    diskNode ??= JsonSerializer.SerializeToNode(deserializedContent, configType, options)!.AsObject();
                    LogPresetDrift(preset, ConfigPresetDrift.Find(configId, diskNode, patch, baseline), logger);
                }

                deserializedContent = ApplyPreset(deserializedContent, configType, preset, patch, options, logger);
            }

            configs[configType] = (BaseConfig)deserializedContent;
        }

        if (activePresets.Count > 0)
        {
            logger?.LogInformation(
                "Config presets applied, later ones win where they overlap: {PresetNames}",
                string.Join(", ", activePresets.Select(preset => preset.Name))
            );
        }

        if (presetState.Inactive.Count > 0)
        {
            logger?.LogInformation(
                "Config presets switched off and not applied: {PresetNames}. Switch them on in the SIC Presets tab",
                string.Join(", ", presetState.Inactive.Select(preset => preset.Name))
            );
        }

        return configs;
    }

    // A patch that no longer fits the config is skipped, so an outdated preset cannot stop the server from starting
    private static object ApplyPreset(
        object config,
        Type configType,
        ConfigPreset preset,
        JsonObject patch,
        JsonSerializerOptions options,
        ILogger? logger
    )
    {
        try
        {
            var patched = JsonMergePatch.Apply(JsonSerializer.SerializeToNode(config, configType, options), patch);
            var patchedConfig = patched?.Deserialize(configType, options);

            if (patchedConfig is not null)
            {
                return patchedConfig;
            }
        }
        catch (JsonException exception)
        {
            logger?.LogError(
                "Config preset {PresetName} could not be applied to {ConfigType}: {Message}",
                preset.Name,
                configType.Name,
                exception.Message
            );
        }

        return config;
    }

    private static void LogPresetDrift(ConfigPreset preset, List<ConfigPresetDrift> drift, ILogger? logger)
    {
        foreach (var entry in drift)
        {
            if (entry.Current is null)
            {
                logger?.LogWarning(
                    "Config preset {PresetName} sets {ConfigId}{Path}, which no longer exists",
                    preset.Name,
                    entry.ConfigId,
                    entry.Path
                );
                continue;
            }

            logger?.LogWarning(
                "Config preset {PresetName} overrides {ConfigId}{Path}, whose default changed from {Baseline} to {Current}",
                preset.Name,
                entry.ConfigId,
                entry.Path,
                entry.Baseline?.ToJsonString() ?? "nothing",
                entry.Current.ToJsonString()
            );
        }
    }

    private static ConfigTypes? GetConfigTypeByFilename(string filename)
    {
        Func<ConfigTypes, bool> filterMethod = (entry => entry.GetValue().Contains(Path.GetFileNameWithoutExtension(filename)));

        if (!Enum.GetValues<ConfigTypes>().Any(filterMethod))
        {
            return null;
        }

        return Enum.GetValues<ConfigTypes>().First(filterMethod);
    }
}
