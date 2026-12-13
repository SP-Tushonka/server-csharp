using NUnit.Framework;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Services.Commerce;

namespace UnitTests.Tests.Services;

[TestFixture]
public class FenceServiceTests
{
    [Test]
    public void PerformPartialRefresh_ManyRefreshes_StaysWithinTheItemTypeLimits()
    {
        var fenceService = DI.GetInstance().GetService<FenceService>();
        var itemHelper = DI.GetInstance().GetService<ItemHelper>();
        var limits = DI.GetInstance().GetService<TraderConfig>().Fence.ItemTypeLimits;

        fenceService.GenerateFenceAssorts();
        for (var i = 0; i < 20; i++)
        {
            fenceService.PerformPartialRefresh();
        }

        var counts = new Dictionary<MongoId, int>();
        foreach (var item in fenceService.GetMainFenceAssort()!.Items)
        {
            if (item.SlotId != "hideout" || item.Upd?.SptPresetId is not null)
            {
                continue;
            }

            foreach (var type in limits.Keys)
            {
                if (itemHelper.IsOfBaseclass(item.Template, type))
                {
                    counts[type] = counts.GetValueOrDefault(type) + 1;
                    break;
                }
            }
        }

        foreach (var (type, count) in counts)
        {
            Assert.That(count, Is.LessThanOrEqualTo(limits[type]), type.ToString());
        }
    }
}
