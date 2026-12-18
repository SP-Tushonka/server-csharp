using NUnit.Framework;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Services.InRaid;

namespace UnitTests.Tests.Services;

[TestFixture]
public class AirdropServiceTests
{
    [TestCase(SptAirdropTypeEnum.barter)]
    [TestCase(SptAirdropTypeEnum.weaponArmor)]
    [TestCase(SptAirdropTypeEnum.foodMedical)]
    [TestCase(SptAirdropTypeEnum.mixed)]
    public void GenerateAirdropLoot_NeverRepeatsAnItemInACrate(SptAirdropTypeEnum type)
    {
        var service = DI.GetInstance().GetService<AirdropService>();
        for (var i = 0; i < 50; i++)
        {
            var crate = service.GenerateAirdropLoot(type).Container.ToList();
            var repeated = crate
                .Where(item => item.ParentId == crate[0].Id)
                .GroupBy(item => item.Template)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key.ToString())
                .ToList();

            Assert.That(repeated, Is.Empty);
        }
    }

    [Test]
    public void GenerateAirdropLoot_LoadsWeaponMagazines()
    {
        var service = DI.GetInstance().GetService<AirdropService>();
        var itemHelper = DI.GetInstance().GetService<ItemHelper>();
        var loaded = 0;
        for (var i = 0; i < 50; i++)
        {
            var crate = service.GenerateAirdropLoot(SptAirdropTypeEnum.weaponArmor).Container.ToList();
            foreach (var weapon in crate.Where(item => item.ParentId == crate[0].Id && itemHelper.IsOfBaseclass(item.Template, BaseClasses.WEAPON)))
            {
                var magazine = crate.FirstOrDefault(item => item.ParentId == weapon.Id && item.SlotId == "mod_magazine");
                if (magazine is not null && crate.Any(item => item.ParentId == magazine.Id && item.SlotId == "cartridges"))
                {
                    loaded++;
                }
            }
        }

        Assert.That(loaded, Is.GreaterThan(0));
    }
}
