using Microsoft.Extensions.DependencyInjection;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Services.Profile;

namespace SPTarkov.Server.Core.Routers.SaveLoad;

/// <summary>
///     Runs the disabled modded content handlers on profiles loaded while the server is running, such as a reload from the web page
/// </summary>
[Injectable(TypePriority = OnLoadOrder.Routers)]
public class DisabledModdedContentSaveLoadRouter(IServiceProvider serviceProvider) : SaveLoadRouter
{
    protected override List<HandledRoute> GetHandledRoutes()
    {
        return [new HandledRoute("spt-disabled-modded-content", false)];
    }

    protected override SptProfile HandleLoadInternal(SptProfile profile)
    {
        // Resolved on use because the service needs SaveServer, and SaveServer is what runs this router
        var service = serviceProvider.GetRequiredService<DisabledModdedContentService>();
        if (service.HasProcessedStartupProfiles && profile.ProfileInfo?.ProfileId is not null)
        {
            service.ProcessProfile(profile.ProfileInfo.ProfileId.Value, profile);
        }

        return profile;
    }
}
