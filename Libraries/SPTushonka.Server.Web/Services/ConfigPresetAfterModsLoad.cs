using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;

namespace SPTarkov.Server.Web.Services;

/// <summary>
///     Sets preset values again once mods have loaded, for mods that create or reload their config while loading
/// </summary>
[Injectable(TypePriority = int.MaxValue)]
public class ConfigPresetAfterModsLoad(IServiceProvider serviceProvider, ILogger<ConfigPresetAfterModsLoad> logger) : IOnLoad
{
    public async Task OnLoadAsync(CancellationToken cancellationToken)
    {
        if (!ConfigEditorService.ActivePresetsHoldModConfigs())
        {
            return;
        }

        try
        {
            await serviceProvider.GetRequiredService<ConfigEditorService>().ApplyPresetsAfterModsLoadAsync();
        }
        catch (Exception exception)
        {
            // Any mod's provider can throw here, which must not stop the server
            logger.LogError(exception, "Config presets could not be applied to mod configs");
        }
    }
}
