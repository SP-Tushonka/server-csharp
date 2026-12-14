using System.Text.Json.Nodes;

namespace SPTarkov.Server.Web.Models.Configs;

/// <summary>
///     One changed key, either in a preset or pending in the editor
/// </summary>
/// <param name="ConfigId">Config the key belongs to</param>
/// <param name="Path">Key path segments</param>
/// <param name="Value">New value, null when the key is removed</param>
/// <param name="PreviousValue">Value being replaced, the SPT default for preset entries. Null when the key did not exist</param>
public sealed record ConfigPresetEntry(string ConfigId, IReadOnlyList<string> Path, JsonNode? Value, JsonNode? PreviousValue)
{
    public string DisplayPath
    {
        get { return "/" + string.Join('/', Path); }
    }
}
