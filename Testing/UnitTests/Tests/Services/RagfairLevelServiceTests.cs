using NUnit.Framework;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Ragfair;

namespace UnitTests.Tests.Services;

[TestFixture]
public class RagfairLevelServiceTests
{
    private RagfairLevelService _levelService = default!;
    private GlobalTable _globalTable = default!;
    private int _minimumLevel;

    [SetUp]
    public void Setup()
    {
        _levelService = DI.GetInstance().GetService<RagfairLevelService>();
        _globalTable = DI.GetInstance().GetService<GlobalTable>();
        _minimumLevel = (int)_globalTable.Configuration.RagFair.MinUserLevel;
    }

    [Test]
    public void IsLocked_BelowTheFleaLevel_LocksItemsWithoutTheirOwnLevel()
    {
        var items = CreateOffer(level => level <= 0);

        Assert.That(_levelService.IsLocked(items, _minimumLevel - 1, out var requiredLevel), Is.True);
        Assert.That(requiredLevel, Is.EqualTo(_minimumLevel));
        Assert.That(_levelService.IsLocked(items, _minimumLevel, out requiredLevel), Is.False);
        Assert.That(requiredLevel, Is.EqualTo(0));
    }

    [Test]
    public void IsLocked_BelowTheFleaLevel_ReportsTheHigherLevelOfTheItem()
    {
        var items = CreateOffer(level => level > _minimumLevel);

        Assert.That(_levelService.IsLocked(items, 1, out var requiredLevel), Is.True);
        Assert.That(requiredLevel, Is.GreaterThan(_minimumLevel));
        Assert.That(_levelService.IsLocked(items, requiredLevel, out _), Is.False);
    }

    [Test]
    public void IsLocked_CategoryLevelsTurnedOff_StillAppliesTheFleaLevel()
    {
        var ragfair = _globalTable.Configuration.RagFair;
        var original = ragfair.RagfairMinUserLevelByCategory;
        ragfair.RagfairMinUserLevelByCategory = false;
        try
        {
            var items = CreateOffer(level => level > _minimumLevel);

            Assert.That(_levelService.IsLocked(items, _minimumLevel - 1, out var requiredLevel), Is.True);
            Assert.That(requiredLevel, Is.EqualTo(_minimumLevel));
            Assert.That(_levelService.IsLocked(items, _minimumLevel, out _), Is.False);
        }
        finally
        {
            ragfair.RagfairMinUserLevelByCategory = original;
        }
    }

    private List<Item> CreateOffer(Func<int, bool> hasWantedLevel)
    {
        foreach (var template in DI.GetInstance().GetService<TemplateTable>().Items.Values)
        {
            if (template.Type != "Item" || template.Properties?.CanSellOnRagfair != true)
            {
                continue;
            }

            _levelService.IsTemplateLocked(template.Id, 0, out var level);
            if (hasWantedLevel(level))
            {
                return [new Item { Id = new MongoId(), Template = template.Id }];
            }
        }

        throw new InvalidOperationException("No flea item has the wanted level");
    }
}
