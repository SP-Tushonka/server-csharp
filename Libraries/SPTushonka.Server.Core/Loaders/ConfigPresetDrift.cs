using System.Text.Json.Nodes;
using SPTarkov.Server.Core.Utils.Json;

namespace SPTarkov.Server.Core.Loaders;

/// <summary>
///     A key a preset overrides whose disk value changed since the preset was saved
/// </summary>
/// <param name="ConfigId">ConfigTypes name of the config</param>
/// <param name="Path">Slash separated path of the key</param>
/// <param name="Baseline">Disk value when the preset was saved</param>
/// <param name="Current">Disk value now, null when the key no longer exists</param>
public sealed record ConfigPresetDrift(string ConfigId, string Path, JsonNode? Baseline, JsonNode? Current)
{
    /// <summary>
    ///     Compare a preset's baseline for one config with the current disk config
    /// </summary>
    /// <param name="configId">ConfigTypes name of the config</param>
    /// <param name="disk">Current disk config, without presets</param>
    /// <param name="patch">The preset's patch for the config</param>
    /// <param name="baseline">The preset's baseline for the config</param>
    /// <returns>One entry per changed default</returns>
    public static List<ConfigPresetDrift> Find(string configId, JsonObject disk, JsonObject patch, JsonObject baseline)
    {
        List<ConfigPresetDrift> drift = [];
        Compare(configId, baseline, JsonMergePatch.Select(disk, patch), string.Empty, drift);
        return drift;
    }

    private static void Compare(string configId, JsonObject baseline, JsonObject current, string path, List<ConfigPresetDrift> drift)
    {
        foreach (var (key, baselineValue) in baseline)
        {
            current.TryGetPropertyValue(key, out var currentValue);
            var childPath = $"{path}/{key}";

            if (baselineValue is JsonObject baselineObject && currentValue is JsonObject currentObject)
            {
                Compare(configId, baselineObject, currentObject, childPath, drift);
                continue;
            }

            if (!JsonNode.DeepEquals(baselineValue, currentValue))
            {
                drift.Add(new ConfigPresetDrift(configId, childPath, baselineValue?.DeepClone(), currentValue?.DeepClone()));
            }
        }
    }
}
