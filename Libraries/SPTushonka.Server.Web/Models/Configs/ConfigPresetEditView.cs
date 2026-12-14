using System.Text.Json.Nodes;

namespace SPTarkov.Server.Web.Models.Configs;

/// <summary>
///     One config with and without a preset
/// </summary>
/// <param name="BaseJson">The config with every other active preset applied</param>
/// <param name="PreviewJson">The base with this preset applied</param>
/// <param name="Patch">Keys the preset sets in this config, empty when it does not change the config</param>
public sealed record ConfigPresetEditView(string BaseJson, string PreviewJson, JsonObject Patch);
