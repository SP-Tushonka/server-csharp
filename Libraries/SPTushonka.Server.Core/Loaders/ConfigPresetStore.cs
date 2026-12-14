using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using SPTarkov.Server.Core.Models.Spt.Config;

namespace SPTarkov.Server.Core.Loaders;

/// <summary>
///     Reads and writes config presets in user/config-presets, plus the ordered list of active preset ids
/// </summary>
public static class ConfigPresetStore
{
    private static readonly string _presetDirectory = Path.Combine("user", "config-presets");
    private static readonly string _legacyDirectory = Path.Combine(_presetDirectory, "legacy");
    private const string ActiveFileName = "active.json";

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    ///     Get the preset files in the preset directory, without the list of active ones
    /// </summary>
    /// <returns>File paths, empty when the directory does not exist</returns>
    public static IReadOnlyList<string> GetPresetFiles()
    {
        if (!Directory.Exists(_presetDirectory))
        {
            return [];
        }

        return Directory
            .GetFiles(_presetDirectory, "*.json", SearchOption.TopDirectoryOnly)
            .Where(file => !string.Equals(Path.GetFileName(file), ActiveFileName, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    /// <summary>
    ///     Check whether a preset file holds full config snapshots instead of patches
    /// </summary>
    /// <param name="filePath">Preset file to check</param>
    /// <returns>True for the old format</returns>
    public static bool IsLegacyFile(string filePath)
    {
        // Only the patch format has a version field
        return ParseFile(filePath) is JsonObject root && !root.ContainsKey("version");
    }

    /// <summary>
    ///     Read a preset file
    /// </summary>
    /// <param name="filePath">File to read</param>
    /// <returns>Preset, or null for legacy files and presets of another version</returns>
    public static ConfigPreset? Read(string filePath)
    {
        var preset = ParseFile(filePath) is JsonObject root ? Deserialize(root) : null;

        return preset is null ? null : preset with { FilePath = filePath };
    }

    /// <summary>
    ///     Read every valid preset, skipping legacy and broken files
    /// </summary>
    /// <param name="logger">Logger for broken files</param>
    /// <returns>Presets in no particular order</returns>
    public static List<ConfigPreset> ReadAll(ILogger? logger = null)
    {
        List<ConfigPreset> presets = [];

        foreach (var file in GetPresetFiles())
        {
            try
            {
                var preset = Read(file);

                if (preset is not null)
                {
                    presets.Add(preset);
                }
            }
            catch (Exception exception) when (exception is JsonException or IOException or NotSupportedException)
            {
                logger?.LogWarning("Config preset {File} could not be read: {Message}", file, exception.Message);
            }
        }

        return presets;
    }

    /// <summary>
    ///     Write a preset to the file it was read from, or to a file named after its id
    /// </summary>
    /// <param name="preset">Preset to write</param>
    /// <returns>The preset with its file path set</returns>
    public static ConfigPreset Write(ConfigPreset preset)
    {
        Directory.CreateDirectory(_presetDirectory);

        var filePath = preset.FilePath ?? Path.Combine(_presetDirectory, $"{preset.Id}.json");
        File.WriteAllText(filePath, Serialize(preset));

        return preset with
        {
            FilePath = filePath,
        };
    }

    public static string Serialize(ConfigPreset preset)
    {
        return JsonSerializer.Serialize(preset, _jsonOptions);
    }

    /// <summary>
    ///     Read preset JSON written by <see cref="Serialize" />
    /// </summary>
    /// <param name="root">Parsed preset JSON</param>
    /// <returns>Preset, or null for legacy JSON and presets of another version</returns>
    public static ConfigPreset? Deserialize(JsonObject root)
    {
        if (!root.ContainsKey("version"))
        {
            return null;
        }

        var preset = root.Deserialize<ConfigPreset>(_jsonOptions);

        return preset is null || preset.Version != ConfigPreset.CurrentVersion || string.IsNullOrWhiteSpace(preset.Id) ? null : preset;
    }

    /// <summary>
    ///     Parse JSON that may hold comments
    /// </summary>
    /// <param name="json">JSON text</param>
    /// <returns>Root node, null for a JSON null</returns>
    public static JsonNode? Parse(string json)
    {
        return JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
    }

    public static void Delete(ConfigPreset preset)
    {
        var filePath = preset.FilePath ?? Path.Combine(_presetDirectory, $"{preset.Id}.json");

        if (File.Exists(filePath))
        {
            File.Delete(filePath);
        }
    }

    /// <summary>
    ///     Move a legacy preset file to the backup directory
    /// </summary>
    /// <param name="filePath">File to move</param>
    public static void ArchiveLegacyFile(string filePath)
    {
        Directory.CreateDirectory(_legacyDirectory);
        File.Move(filePath, Path.Combine(_legacyDirectory, Path.GetFileName(filePath)), overwrite: true);
    }

    /// <summary>
    ///     Read which presets are turned on
    /// </summary>
    /// <param name="logger">Logger for a broken list</param>
    /// <returns>Preset ids, lowest priority first</returns>
    public static List<string> ReadActiveIds(ILogger? logger = null)
    {
        var filePath = Path.Combine(_presetDirectory, ActiveFileName);

        if (!File.Exists(filePath))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(File.ReadAllText(filePath), _jsonOptions) ?? [];
        }
        catch (Exception exception) when (exception is JsonException or IOException)
        {
            logger?.LogWarning("Active config preset list {File} could not be read: {Message}", filePath, exception.Message);
            return [];
        }
    }

    public static void WriteActiveIds(IEnumerable<string> presetIds)
    {
        Directory.CreateDirectory(_presetDirectory);
        File.WriteAllText(Path.Combine(_presetDirectory, ActiveFileName), JsonSerializer.Serialize(presetIds, _jsonOptions));
    }

    /// <summary>
    ///     Split the stored presets into active and inactive ones
    /// </summary>
    /// <param name="logger">Logger for missing, broken and legacy presets</param>
    /// <returns>Both lists</returns>
    public static ConfigPresetStartupState ReadStartupState(ILogger? logger = null)
    {
        var presetsById = ReadAll(logger).DistinctBy(preset => preset.Id).ToDictionary(preset => preset.Id, StringComparer.Ordinal);
        List<ConfigPreset> active = [];

        foreach (var presetId in ReadActiveIds(logger).Distinct())
        {
            if (presetsById.TryGetValue(presetId, out var preset))
            {
                active.Add(preset);
                continue;
            }

            logger?.LogWarning(
                "Active config preset {PresetId} has no preset file in {Directory}, skipping it",
                presetId,
                _presetDirectory
            );
        }

        var legacyFiles = GetPresetFiles().Where(IsLegacyFileOrFalse).Select(Path.GetFileName).ToList();

        if (legacyFiles.Count > 0)
        {
            logger?.LogWarning(
                "Config presets in the old format are not applied until the SIC config editor migrates them: {Files}",
                string.Join(", ", legacyFiles)
            );
        }

        var inactive = presetsById.Values.Except(active).OrderBy(preset => preset.Name, StringComparer.OrdinalIgnoreCase).ToList();

        return new ConfigPresetStartupState(active, inactive);
    }

    private static bool IsLegacyFileOrFalse(string filePath)
    {
        try
        {
            return IsLegacyFile(filePath);
        }
        catch (Exception exception) when (exception is JsonException or IOException)
        {
            return false;
        }
    }

    private static JsonNode? ParseFile(string filePath)
    {
        return Parse(File.ReadAllText(filePath));
    }
}

/// <param name="Active">Presets applied at startup, lowest priority first</param>
/// <param name="Inactive">Stored presets that are switched off, by name</param>
public sealed record ConfigPresetStartupState(List<ConfigPreset> Active, List<ConfigPreset> Inactive);
