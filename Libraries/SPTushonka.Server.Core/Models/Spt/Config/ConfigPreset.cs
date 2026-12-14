using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace SPTarkov.Server.Core.Models.Spt.Config;

/// <summary>
///     Named set of config changes, stored as one merge patch per config against the clean disk config
/// </summary>
public sealed record ConfigPreset
{
    public const int CurrentVersion = 2;

    [JsonPropertyName("version")]
    public int Version { get; init; } = CurrentVersion;

    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    /// <summary>
    ///     Merge patch per config, keyed by the ConfigTypes name
    /// </summary>
    [JsonPropertyName("configs")]
    public required Dictionary<string, JsonObject> Configs { get; init; }

    /// <summary>
    ///     Disk values of the patched keys when the preset was saved, for spotting defaults SPT changed since
    /// </summary>
    [JsonPropertyName("baselines")]
    public Dictionary<string, JsonObject> Baselines { get; init; } = [];

    [JsonPropertyName("createdAt")]
    public DateTimeOffset CreatedAt { get; init; }

    [JsonPropertyName("updatedAt")]
    public DateTimeOffset UpdatedAt { get; init; }

    /// <summary>
    ///     File the preset was read from, so hand placed files are updated and deleted in place
    /// </summary>
    [JsonIgnore]
    public string? FilePath { get; init; }
}
