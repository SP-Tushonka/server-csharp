using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Bots;
using SPTarkov.Server.Core.Utils;

namespace SPTarkov.Server.Core.Helpers.Bot;

[Injectable]
public class BotWeaponGeneratorHelper(
    ISptLogger<BotWeaponGeneratorHelper> logger,
    ItemHelper itemHelper,
    WeightedRandomHelper weightedRandomHelper,
    BotGeneratorHelper botGeneratorHelper,
    RandomUtil randomUtil
)
{
    private static readonly HashSet<string> _magCheck = ["CylinderMagazine", "SpringDrivenCylinder"];

    /// <summary>
    ///     Get a randomized number of bullets for a specific magazine
    /// </summary>
    /// <param name="magCounts">Weights of magazines</param>
    /// <param name="magTemplate">Magazine to generate bullet count for</param>
    /// <returns>Bullet count number</returns>
    public double? GetRandomizedBulletCount(GenerationData magCounts, TemplateItem magTemplate)
    {
        var randomizedMagazineCount = Math.Max(GetRandomizedMagazineCount(magCounts), 1); // Never return lower than 1 to prevent a multiplication by 0
        var parentItem = itemHelper.GetItem(magTemplate.Parent).Value;
        if (parentItem is null)
        {
            logger.Error($"Parent item null when trying to get randomized bullet count for: {magTemplate.Id}");
            return null;
        }

        double? chamberBulletCount;
        if (MagazineIsCylinderRelated(parentItem.Name ?? string.Empty))
        {
            var firstSlotAmmoTpl =
                magTemplate.Properties?.Cartridges?.FirstOrDefault()?.Properties?.Filters?.First().Filter?.FirstOrDefault()
                ?? MongoId.Empty();
            var ammoMaxStackSize = itemHelper.GetItem(firstSlotAmmoTpl).Value?.Properties?.StackMaxSize ?? 1;
            chamberBulletCount =
                ammoMaxStackSize == 1
                    ? 1 // Rotating grenade launcher
                    : magTemplate.Properties?.Slots?.Count(); // Shotguns/revolvers. We count the number of camoras as the _max_count of the magazine is 0
        }
        else if (parentItem.Id == BaseClasses.LAUNCHER)
        {
            // Underbarrel launchers can only have 1 chambered grenade
            chamberBulletCount = 1;
        }
        else
        {
            chamberBulletCount = magTemplate.Properties?.Cartridges?.First().MaxCount;
        }

        // Get the amount of bullets that would fit in the internal magazine
        // and multiply by how many magazines were supposed to be created
        return chamberBulletCount * randomizedMagazineCount;
    }

    /// <summary>
    ///     Get a randomized count of magazines
    /// </summary>
    /// <param name="magCounts">Min and max value returned value can be between</param>
    /// <returns>Numerical value of magazine count</returns>
    public int GetRandomizedMagazineCount(GenerationData magCounts)
    {
        return (int)weightedRandomHelper.GetWeightedValue(magCounts.Weights);
    }

    /// <summary>
    ///     Is this magazine cylinder related (revolvers and grenade launchers)
    /// </summary>
    /// <param name="magazineParentName">The name of the magazines parent</param>
    /// <returns>True if it is cylinder related</returns>
    public bool MagazineIsCylinderRelated(string magazineParentName)
    {
        return _magCheck.Contains(magazineParentName);
    }

    /// <summary>
    ///     Create a magazine using the parameters given
    /// </summary>
    /// <param name="magazineTpl">Tpl of the magazine to create</param>
    /// <param name="ammoTpl">Ammo to add to magazine</param>
    /// <param name="magTemplate">Template object of magazine</param>
    /// <returns>Item array</returns>
    public List<Item> CreateMagazineWithAmmo(MongoId magazineTpl, MongoId ammoTpl, TemplateItem magTemplate)
    {
        List<Item> magazine = [new() { Id = new MongoId(), Template = magazineTpl }];

        itemHelper.FillMagazineWithCartridge(magazine, magTemplate, ammoTpl, 1);

        return magazine;
    }

    /// <summary>
    ///     Add loose stacks of a cartridge to a bot's inventory, each stack sized at random within the given share of a full stack
    /// </summary>
    /// <param name="botId">Bots unique identifier</param>
    /// <param name="ammoTemplate">Cartridge to add</param>
    /// <param name="looseAmmo">Number of stacks, their size and the containers they go into</param>
    /// <param name="inventory">Bot inventory to add the stacks to</param>
    public void AddLooseAmmoStacks(MongoId botId, TemplateItem ammoTemplate, LooseAmmoGeneration looseAmmo, BotBaseInventory inventory)
    {
        var fullStack = Math.Max(ammoTemplate.Properties?.StackMaxSize ?? 1, 1);
        var smallest = Math.Clamp((int)Math.Ceiling(looseAmmo.StackSize.Min * fullStack), 1, fullStack);
        var largest = Math.Clamp((int)Math.Floor(looseAmmo.StackSize.Max * fullStack), smallest, fullStack);

        for (var i = 0; i < looseAmmo.StackCount; i++)
        {
            var stack = new Item
            {
                Id = new MongoId(),
                Template = ammoTemplate.Id,
                Upd = new Upd { StackObjectsCount = randomUtil.GetInt(smallest, largest) },
            };

            var result = botGeneratorHelper.AddItemWithChildrenToEquipmentSlot(
                botId,
                looseAmmo.Containers,
                stack.Id,
                stack.Template,
                [stack],
                inventory
            );
            if (result is ItemAddedResult.NO_SPACE or ItemAddedResult.NO_CONTAINERS)
            {
                break;
            }
        }
    }

    /// <summary>
    ///     Add a specific number of cartridges to a bots inventory (defaults to vest and pockets)
    /// </summary>
    /// <param name="botId">Bots unique identifier</param>
    /// <param name="ammoTpl">Ammo tpl to add to vest/pockets</param>
    /// <param name="cartridgeCount">Number of cartridges to add to vest/pockets</param>
    /// <param name="inventory">Bot inventory to add cartridges to</param>
    /// <param name="equipmentSlotsToAddTo">What equipment slots should bullets be added into</param>
    public void AddAmmoIntoEquipmentSlots(
        MongoId botId,
        MongoId ammoTpl,
        int cartridgeCount,
        BotBaseInventory inventory,
        HashSet<EquipmentSlots>? equipmentSlotsToAddTo = null
    )
    {
        // null guard input param
        equipmentSlotsToAddTo ??= [EquipmentSlots.TacticalVest, EquipmentSlots.Pockets];

        var ammoItems = itemHelper.SplitStack(
            new Item
            {
                Id = new MongoId(),
                Template = ammoTpl,
                Upd = new Upd { StackObjectsCount = cartridgeCount },
            }
        );

        foreach (var ammoItem in ammoItems)
        {
            var result = botGeneratorHelper.AddItemWithChildrenToEquipmentSlot(
                botId,
                equipmentSlotsToAddTo,
                ammoItem.Id,
                ammoItem.Template,
                [ammoItem],
                inventory
            );

            if (result != ItemAddedResult.SUCCESS)
            {
                logger.Debug($"Unable to add ammo: {ammoItem.Template} to bot inventory, {result.ToString()}");

                if (result is ItemAddedResult.NO_SPACE or ItemAddedResult.NO_CONTAINERS)
                // If there's no space for 1 stack or no containers to hold item, there's no space for the others
                {
                    break;
                }
            }
        }
    }
}
