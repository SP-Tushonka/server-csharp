using SPTarkov.Server.Core.Models.Enums;

namespace SPTarkov.Server.Web.Models.Configs;

public sealed record ConfigEditorConfigSummary(
    string Id,
    string DisplayName,
    string FileName,
    ConfigTypes? ConfigType,
    Type RuntimeType,
    bool ModifiedByMods,
    bool IsRegisteredConfig
)
{
    /// <summary>
    ///     True for server configs and for mod configs that turned presets on
    /// </summary>
    public bool SupportsPresets { get; init; }
}
