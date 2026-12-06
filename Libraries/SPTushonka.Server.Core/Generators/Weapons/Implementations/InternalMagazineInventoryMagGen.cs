using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Helpers.Bot;
using SPTarkov.Server.Core.Models.Enums;

namespace SPTarkov.Server.Core.Generators.Weapons.Implementations;

[Injectable]
public class InternalMagazineInventoryMagGen(BotWeaponGeneratorHelper botWeaponGeneratorHelper) : InventoryMagGen, IInventoryMagGen
{
    public int GetPriority()
    {
        return 0;
    }

    public bool CanHandleInventoryMagGen(InventoryMagGen inventoryMagGen)
    {
        return inventoryMagGen.GetMagazineTemplate().Properties.ReloadMagType == ReloadMode.InternalMagazine;
    }

    public void Process(InventoryMagGen inventoryMagGen)
    {
        var looseAmmo = inventoryMagGen.GetLooseAmmo();
        if (looseAmmo is not null)
        {
            botWeaponGeneratorHelper.AddLooseAmmoStacks(
                inventoryMagGen.GetBotId(),
                inventoryMagGen.GetAmmoTemplate(),
                looseAmmo,
                inventoryMagGen.GetPmcInventory()
            );
            return;
        }

        var bulletCount = botWeaponGeneratorHelper.GetRandomizedBulletCount(
            inventoryMagGen.GetMagCount(),
            inventoryMagGen.GetMagazineTemplate()
        );
        botWeaponGeneratorHelper.AddAmmoIntoEquipmentSlots(
            inventoryMagGen.GetBotId(),
            inventoryMagGen.GetAmmoTemplate().Id,
            (int)bulletCount,
            inventoryMagGen.GetPmcInventory(),
            null
        );
    }
}
