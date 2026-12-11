using System.Collections.Frozen;
using Microsoft.Extensions.Logging;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Generators.Loot;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Helpers.Bot;
using SPTarkov.Server.Core.Helpers.InRaid;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Match;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Bots;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Services;
using SPTarkov.Server.Core.Services.Bot;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Utils;

namespace SPTarkov.Server.Core.Generators.Bot;

[Injectable]
public class BotInventoryGenerator(
    ISptLogger<BotInventoryGenerator> logger,
    RandomUtil randomUtil,
    ProfileActivityService profileActivityService,
    BotWeaponGenerator botWeaponGenerator,
    BotLootGenerator botLootGenerator,
    BotGeneratorHelper botGeneratorHelper,
    ProfileHelper profileHelper,
    BotHelper botHelper,
    WeightedRandomHelper weightedRandomHelper,
    ItemHelper itemHelper,
    WeatherHelper weatherHelper,
    ServerLocalisationService serverLocalisationService,
    BotEquipmentFilterService botEquipmentFilterService,
    BotEquipmentModPoolService botEquipmentModPoolService,
    BotEquipmentModGenerator botEquipmentModGenerator,
    BotItemBuildHelper botItemBuildHelper,
    BotInventoryContainerService botInventoryContainerService,
    BotConfig botConfig,
    PmcConfig pmcConfig
)
{
    // Slots handled individually inside `GenerateAndAddEquipmentToBot`
    private static readonly FrozenSet<EquipmentSlots> _equipmentSlotsWithInventory =
    [
        EquipmentSlots.Pockets,
        EquipmentSlots.TacticalVest,
        EquipmentSlots.Backpack,
        EquipmentSlots.SecuredContainer,
    ];

    // Slots handled individually inside `GenerateAndAddEquipmentToBot`
    private static readonly HashSet<EquipmentSlots> _excludedEquipmentSlots =
    [
        EquipmentSlots.Pockets,
        EquipmentSlots.FirstPrimaryWeapon,
        EquipmentSlots.SecondPrimaryWeapon,
        EquipmentSlots.Holster,
        EquipmentSlots.ArmorVest,
        EquipmentSlots.TacticalVest,
        EquipmentSlots.FaceCover,
        EquipmentSlots.Headwear,
        EquipmentSlots.Earpiece,
    ];

    private readonly FrozenSet<string> _slotsToCheck = [nameof(EquipmentSlots.Pockets), nameof(EquipmentSlots.SecuredContainer)];

    /// <summary>
    ///     Add equipment/weapons/loot to bot
    /// </summary>
    /// <param name="botId">Bots unique identifier</param>
    /// <param name="sessionId">Session id</param>
    /// <param name="botJsonTemplate">Base json db file for the bot having its loot generated</param>
    /// <param name="botGenerationDetails">Details related to generating a bot</param>
    /// <returns>PmcInventory object with equipment/weapons/loot</returns>
    public BotBaseInventory GenerateInventory(
        MongoId botId,
        MongoId sessionId,
        BotType botJsonTemplate,
        BotGenerationDetails botGenerationDetails
    )
    {
        var templateInventory = botJsonTemplate.BotInventory;
        var wornItemChances = botJsonTemplate.BotChances;
        var itemGenerationLimitsMinMax = botJsonTemplate.BotGeneration;

        // Generate base inventory with no items
        var botInventory = GenerateInventoryBase();

        // Get generated raid details bot will be spawned in
        var raidConfig = profileActivityService.GetProfileActivityRaidData(sessionId)?.RaidConfiguration;

        GenerateAndAddEquipmentToBot(botId, sessionId, templateInventory, wornItemChances, botInventory, botGenerationDetails, raidConfig);

        // Roll weapon spawns (primary/secondary/holster) and generate a weapon for each roll that passed
        GenerateAndAddWeaponsToBot(
            botId,
            templateInventory,
            wornItemChances,
            sessionId,
            botInventory,
            botGenerationDetails,
            itemGenerationLimitsMinMax
        );

        // Pick loot and add to bots containers (rig/backpack/pockets/secure)
        botLootGenerator.GenerateLoot(botId, sessionId, botJsonTemplate, botGenerationDetails, botInventory);

        // Inventory cache isn't needed, clear to save memory
        if (botGenerationDetails.ClearBotContainerCacheAfterGeneration)
        {
            botInventoryContainerService.ClearCache(botId);
        }

        return botInventory;
    }

    /// <summary>
    ///     Create a pmcInventory object with all the base/generic items needed
    /// </summary>
    /// <returns>PmcInventory object</returns>
    public BotBaseInventory GenerateInventoryBase()
    {
        var equipmentId = new MongoId();
        var stashId = new MongoId();
        var questRaidItemsId = new MongoId();
        var questStashItemsId = new MongoId();
        var sortingTableId = new MongoId();
        var hideoutCustomizationStashId = new MongoId();

        return new BotBaseInventory
        {
            Items =
            [
                new Item { Id = equipmentId, Template = ItemTpl.INVENTORY_DEFAULT },
                new Item { Id = stashId, Template = ItemTpl.STASH_STANDARD_STASH_10X30 },
                new Item { Id = questRaidItemsId, Template = ItemTpl.STASH_QUESTRAID },
                new Item { Id = questStashItemsId, Template = ItemTpl.STASH_QUESTOFFLINE },
                new Item { Id = sortingTableId, Template = ItemTpl.SORTINGTABLE_SORTING_TABLE },
                new Item { Id = hideoutCustomizationStashId, Template = ItemTpl.HIDEOUTAREACONTAINER_CUSTOMIZATION },
            ],
            Equipment = equipmentId,
            Stash = stashId,
            QuestRaidItems = questRaidItemsId,
            QuestStashItems = questStashItemsId,
            SortingTable = sortingTableId,
            HideoutAreaStashes = new Dictionary<string, MongoId>(),
            FastPanel = new Dictionary<string, MongoId>(),
            FavoriteItems = [],
            HideoutCustomizationStashId = hideoutCustomizationStashId,
        };
    }

    /// <summary>
    ///     Add equipment to a bot
    /// </summary>
    /// <param name="botId">Bots unique identifier</param>
    /// <param name="sessionId">Session id</param>
    /// <param name="templateInventory">bot/x.json data from db</param>
    /// <param name="wornItemChances">Chances items will be added to bot</param>
    /// <param name="botInventory">Inventory to add equipment to</param>
    /// <param name="botGenerationDetails">Details related to generating a bot</param>
    /// <param name="raidConfig">RadiConfig</param>
    public void GenerateAndAddEquipmentToBot(
        MongoId botId,
        MongoId sessionId,
        BotTypeInventory templateInventory,
        Chances wornItemChances,
        BotBaseInventory botInventory,
        BotGenerationDetails botGenerationDetails,
        GetRaidConfigurationRequestData? raidConfig
    )
    {
        if (
            !botConfig.Equipment.TryGetValue(
                botGeneratorHelper.GetBotEquipmentRole(botGenerationDetails.RoleLowercase),
                out var botEquipConfig
            )
        )
        {
            logger.Error($"Bot Equipment generation failed, unable to find equipment filters for: {botGenerationDetails.RoleLowercase}");

            return;
        }
        var randomistionDetails = botHelper.GetBotRandomizationDetails(botGenerationDetails.BotLevel, botEquipConfig);

        // Apply nighttime changes if its nighttime + there's changes to make
        if (
            randomistionDetails?.NighttimeChanges is not null
            && randomistionDetails.EquipmentMods is not null
            && raidConfig is not null
            && weatherHelper.IsNightTime(raidConfig.TimeVariant, raidConfig.Location)
        )
        {
            // The details come from the config shared by every bot, so the night changes go on a copy
            randomistionDetails = randomistionDetails with
            {
                EquipmentMods = new Dictionary<string, double>(randomistionDetails.EquipmentMods),
            };

            foreach (var (equipment, weight) in randomistionDetails.NighttimeChanges.EquipmentModsModifiers)
            {
                if (randomistionDetails.EquipmentMods.TryGetValue(equipment, out var value))
                {
                    // Never let mod chance go outside 0 - 100
                    var newWeight = weight + value;
                    randomistionDetails.EquipmentMods[equipment] = Math.Clamp(newWeight, 0, 100);
                }
            }
        }

        // Is PMC + generating armband + armband forcing is enabled
        if (pmcConfig.ForceArmband.Enabled && botGenerationDetails.IsPmc)
        {
            // Replace armband pool with single tpl from config
            if (templateInventory.Equipment.TryGetValue(EquipmentSlots.ArmBand, out var armbands))
            {
                // Get tpl based on pmc side
                var armbandTpl =
                    botGenerationDetails.RoleLowercase == "pmcusec" ? pmcConfig.ForceArmband.Usec : pmcConfig.ForceArmband.Bear;

                armbands.Clear();
                armbands.Add(armbandTpl, 1);

                // Force armband spawn to 100%
                wornItemChances.EquipmentChances["Armband"] = 100;
            }
        }

        // Get profile of player generating bots, we use their level later on
        var pmcProfile = profileHelper.GetPmcProfile(sessionId);
        var botEquipmentRole = botGeneratorHelper.GetBotEquipmentRole(botGenerationDetails.RoleLowercase);

        // Iterate over all equipment slots of bot, do it in specific order to reduce conflicts
        // e.g. ArmorVest should be generated after TacticalVest
        // or FACE_COVER before HEADWEAR
        foreach (var (equipmentSlot, itemsWithWeightPool) in templateInventory.Equipment)
        {
            // Skip some slots as they need to be done in a specific order + with specific parameter values
            // e.g. Weapons
            if (_excludedEquipmentSlots.Contains(equipmentSlot))
            {
                continue;
            }

            GenerateEquipment(
                new GenerateEquipmentProperties
                {
                    BotId = botId,
                    RootEquipmentSlot = equipmentSlot,
                    RootEquipmentPool = itemsWithWeightPool,
                    ModPool = templateInventory.Mods,
                    EquipmentBuilds = templateInventory.EquipmentBuilds,
                    SpawnChances = wornItemChances,
                    BotData = new BotData
                    {
                        Role = botGenerationDetails.RoleLowercase,
                        Level = botGenerationDetails.BotLevel,
                        EquipmentRole = botEquipmentRole,
                    },
                    Inventory = botInventory,
                    BotEquipmentConfig = botEquipConfig,
                    RandomisationDetails = randomistionDetails,
                    GeneratingPlayerLevel = pmcProfile?.Info?.Level ?? 1,
                }
            );
        }

        // Generate below in specific order
        GenerateEquipment(
            new GenerateEquipmentProperties
            {
                BotId = botId,
                RootEquipmentSlot = EquipmentSlots.Pockets,
                RootEquipmentPool = templateInventory.Equipment.GetValueOrDefault(EquipmentSlots.Pockets),
                ModPool = templateInventory.Mods,
                EquipmentBuilds = templateInventory.EquipmentBuilds,
                SpawnChances = wornItemChances,
                BotData = new BotData
                {
                    Role = botGenerationDetails.RoleLowercase,
                    Level = botGenerationDetails.BotLevel,
                    EquipmentRole = botEquipmentRole,
                },
                Inventory = botInventory,
                BotEquipmentConfig = botEquipConfig,
                RandomisationDetails = randomistionDetails,
                GenerateModsBlacklist = [ItemTpl.POCKETS_1X4_TUE, ItemTpl.POCKETS_LARGE],
                GeneratingPlayerLevel = pmcProfile?.Info?.Level ?? 1,
            }
        );

        GenerateEquipment(
            new GenerateEquipmentProperties
            {
                BotId = botId,
                RootEquipmentSlot = EquipmentSlots.FaceCover,
                RootEquipmentPool = templateInventory.Equipment[EquipmentSlots.FaceCover],
                ModPool = templateInventory.Mods,
                EquipmentBuilds = templateInventory.EquipmentBuilds,
                SpawnChances = wornItemChances,
                BotData = new BotData
                {
                    Role = botGenerationDetails.RoleLowercase,
                    Level = botGenerationDetails.BotLevel,
                    EquipmentRole = botEquipmentRole,
                },
                Inventory = botInventory,
                BotEquipmentConfig = botEquipConfig,
                RandomisationDetails = randomistionDetails,
                GeneratingPlayerLevel = pmcProfile?.Info?.Level ?? 1,
            }
        );

        GenerateEquipment(
            new GenerateEquipmentProperties
            {
                BotId = botId,
                RootEquipmentSlot = EquipmentSlots.Headwear,
                RootEquipmentPool = templateInventory.Equipment[EquipmentSlots.Headwear],
                ModPool = templateInventory.Mods,
                EquipmentBuilds = templateInventory.EquipmentBuilds,
                SpawnChances = wornItemChances,
                BotData = new BotData
                {
                    Role = botGenerationDetails.RoleLowercase,
                    Level = botGenerationDetails.BotLevel,
                    EquipmentRole = botEquipmentRole,
                },
                Inventory = botInventory,
                BotEquipmentConfig = botEquipConfig,
                RandomisationDetails = randomistionDetails,
                GeneratingPlayerLevel = pmcProfile?.Info?.Level ?? 1,
            }
        );

        GenerateEquipment(
            new GenerateEquipmentProperties
            {
                BotId = botId,
                RootEquipmentSlot = EquipmentSlots.Earpiece,
                RootEquipmentPool = templateInventory.Equipment[EquipmentSlots.Earpiece],
                ModPool = templateInventory.Mods,
                EquipmentBuilds = templateInventory.EquipmentBuilds,
                SpawnChances = wornItemChances,
                BotData = new BotData
                {
                    Role = botGenerationDetails.RoleLowercase,
                    Level = botGenerationDetails.BotLevel,
                    EquipmentRole = botEquipmentRole,
                },
                Inventory = botInventory,
                BotEquipmentConfig = botEquipConfig,
                RandomisationDetails = randomistionDetails,
                GeneratingPlayerLevel = pmcProfile?.Info?.Level ?? 1,
            }
        );

        var hasArmorVest = GenerateEquipment(
            new GenerateEquipmentProperties
            {
                BotId = botId,
                RootEquipmentSlot = EquipmentSlots.ArmorVest,
                RootEquipmentPool = templateInventory.Equipment[EquipmentSlots.ArmorVest],
                ModPool = templateInventory.Mods,
                EquipmentBuilds = templateInventory.EquipmentBuilds,
                SpawnChances = wornItemChances,
                BotData = new BotData
                {
                    Role = botGenerationDetails.RoleLowercase,
                    Level = botGenerationDetails.BotLevel,
                    EquipmentRole = botEquipmentRole,
                },
                Inventory = botInventory,
                BotEquipmentConfig = botEquipConfig,
                RandomisationDetails = randomistionDetails,
                GeneratingPlayerLevel = pmcProfile?.Info?.Level ?? 1,
            }
        );

        // Bot has no armor vest and flagged to be forced to wear armored rig in this event
        if (botEquipConfig.ForceOnlyArmoredRigWhenNoArmor.GetValueOrDefault(false) && !hasArmorVest)
        // Filter rigs down to only those with armor
        {
            FilterRigsToThoseWithProtection(templateInventory.Equipment, botGenerationDetails.RoleLowercase);
        }

        // Optimisation - Remove armored rigs from pool
        if (hasArmorVest)
        // Filter rigs down to only those with armor
        {
            FilterRigsToThoseWithoutProtection(templateInventory.Equipment, botGenerationDetails.RoleLowercase);
        }

        // Bot is flagged as always needing a vest
        if (botEquipConfig.ForceRigWhenNoVest.GetValueOrDefault(false) && !hasArmorVest)
        {
            wornItemChances.EquipmentChances["TacticalVest"] = 100;
        }

        GenerateEquipment(
            new GenerateEquipmentProperties
            {
                BotId = botId,
                RootEquipmentSlot = EquipmentSlots.TacticalVest,
                RootEquipmentPool = templateInventory.Equipment[EquipmentSlots.TacticalVest],
                ModPool = templateInventory.Mods,
                EquipmentBuilds = templateInventory.EquipmentBuilds,
                SpawnChances = wornItemChances,
                BotData = new BotData
                {
                    Role = botGenerationDetails.RoleLowercase,
                    Level = botGenerationDetails.BotLevel,
                    EquipmentRole = botEquipmentRole,
                },
                Inventory = botInventory,
                BotEquipmentConfig = botEquipConfig,
                RandomisationDetails = randomistionDetails,
                GeneratingPlayerLevel = pmcProfile?.Info?.Level ?? 1,
            }
        );
    }

    /// <summary>
    ///     Remove non-armored rigs from parameter data
    /// </summary>
    /// <param name="templateEquipment">Equipment to filter TacticalVest of</param>
    /// <param name="botRole">Role of bot vests are being filtered for</param>
    public void FilterRigsToThoseWithProtection(Dictionary<EquipmentSlots, Dictionary<MongoId, double>> templateEquipment, string botRole)
    {
        var tacVestsWithArmor = templateEquipment[EquipmentSlots.TacticalVest]
            .Where(kvp => itemHelper.ItemHasSlots(kvp.Key))
            .ToDictionary(kvp => kvp.Key, kvp => kvp.Value);

        if (!tacVestsWithArmor.Any())
        {
            if (logger.IsLogEnabled(LogLevel.Debug))
            {
                logger.Debug($"Unable to filter to only armored rigs as bot: {botRole} has none in pool");
            }

            return;
        }

        templateEquipment[EquipmentSlots.TacticalVest] = tacVestsWithArmor;
    }

    /// <summary>
    ///     Remove armored rigs from parameter data
    /// </summary>
    /// <param name="templateEquipment">Equipment to filter TacticalVest by</param>
    /// <param name="botRole">Role of bot vests are being filtered for</param>
    /// <param name="allowEmptyResult">Should the function return all rigs when 0 unarmored are found</param>
    public void FilterRigsToThoseWithoutProtection(
        Dictionary<EquipmentSlots, Dictionary<MongoId, double>> templateEquipment,
        string botRole,
        bool allowEmptyResult = true
    )
    {
        var tacVestsWithoutArmor = templateEquipment[EquipmentSlots.TacticalVest]
            .Where(kvp => !itemHelper.ItemHasSlots(kvp.Key))
            .ToDictionary(kvp => kvp.Key, kvp => kvp.Value);

        if (!allowEmptyResult && !tacVestsWithoutArmor.Any())
        {
            if (logger.IsLogEnabled(LogLevel.Debug))
            {
                logger.Debug($"Unable to filter to only unarmored rigs as bot: {botRole} has none in pool");
            }

            return;
        }

        templateEquipment[EquipmentSlots.TacticalVest] = tacVestsWithoutArmor;
    }

    /// <summary>
    ///     Add a piece of equipment with mods to inventory from the provided pools
    /// </summary>
    /// <param name="settings">Values to adjust how item is chosen and added to bot</param>
    /// <returns>true when item added</returns>
    public bool GenerateEquipment(GenerateEquipmentProperties settings)
    {
        double? spawnChance = _slotsToCheck.Contains(settings.RootEquipmentSlot.ToString())
            ? 100
            : settings.SpawnChances.EquipmentChances.GetValueOrDefault(settings.RootEquipmentSlot.ToString());

        if (!spawnChance.HasValue)
        {
            logger.Warning(serverLocalisationService.GetText("bot-no_spawn_chance_defined_for_equipment_slot", settings.RootEquipmentSlot));

            return false;
        }

        // Roll dice on equipment item
        var shouldSpawn = randomUtil.GetChance100(spawnChance.Value);
        if (shouldSpawn && settings.RootEquipmentPool?.Count != 0)
        {
            TemplateItem? pickedItemDb = null;
            var found = false;

            // Limit attempts to find a compatible item as it's expensive to check them all
            var maxAttempts = Math.Round(settings.RootEquipmentPool.Count * 0.75); // Roughly 75% of pool size
            var attempts = 0;
            while (!found)
            {
                if (settings.RootEquipmentPool.Count == 0)
                {
                    return false;
                }

                var chosenItemTpl = weightedRandomHelper.GetWeightedValue(settings.RootEquipmentPool);
                var dbResult = itemHelper.GetItem(chosenItemTpl);

                if (!dbResult.Key)
                {
                    logger.Error(serverLocalisationService.GetText("bot-missing_item_template", chosenItemTpl));
                    if (logger.IsLogEnabled(LogLevel.Debug))
                    {
                        logger.Debug($"EquipmentSlot-> {settings.RootEquipmentSlot}");
                    }

                    // Remove picked item
                    settings.RootEquipmentPool.Remove(chosenItemTpl);

                    attempts++;

                    continue;
                }

                // Is the chosen item compatible with other items equipped
                var compatibilityResult = botGeneratorHelper.IsItemIncompatibleWithCurrentItems(
                    settings.Inventory.Items,
                    chosenItemTpl,
                    settings.RootEquipmentSlot.ToString()
                );
                if (compatibilityResult.Incompatible ?? false)
                {
                    // Tried x different items that failed, stop
                    if (attempts > maxAttempts)
                    {
                        return false;
                    }

                    // Remove picked item from pool
                    settings.RootEquipmentPool.Remove(chosenItemTpl);

                    // Increment times tried
                    attempts++;
                }
                else
                {
                    // Success
                    found = true;
                    pickedItemDb = dbResult.Value;
                }
            }

            // Create root item
            var id = new MongoId();
            Item item = new()
            {
                Id = id,
                Template = pickedItemDb.Id,
                ParentId = settings.Inventory.Equipment,
                SlotId = settings.RootEquipmentSlot.ToString(),
                Upd = botGeneratorHelper.GenerateExtraPropertiesForItem(pickedItemDb, settings.BotData.Role, true),
            };

            var botEquipBlacklist = botEquipmentFilterService.GetBotEquipmentBlacklist(
                settings.BotData.EquipmentRole,
                settings.GeneratingPlayerLevel.GetValueOrDefault(1)
            );

            // Edge case: Filter the armor items mod pool if bot exists in config dict + config has armor slot
            if (
                botConfig.Equipment.ContainsKey(settings.BotData.EquipmentRole)
                && settings.RandomisationDetails?.RandomisedArmorSlots != null
                && settings.RandomisationDetails.RandomisedArmorSlots.Contains(settings.RootEquipmentSlot.ToString())
            )
            // Filter out mods from relevant blacklist
            {
                settings.ModPool[pickedItemDb.Id] = GetFilteredDynamicModsForItem(pickedItemDb.Id, botEquipBlacklist.Equipment);
            }

            var itemIsOnGenerateModBlacklist =
                settings.GenerateModsBlacklist != null && settings.GenerateModsBlacklist.Contains(pickedItemDb.Id);
            var build = itemIsOnGenerateModBlacklist ? null : PickCompatibleEquipmentBuild(settings, pickedItemDb.Id);
            if (build is not null)
            {
                settings.Inventory.Items.Add(item);
                botItemBuildHelper.AddBuildParts(build, id, settings.Inventory.Items, settings.ModPool, settings.BotData.Role);
            }
            // Does item have slots for sub-mods to be inserted into
            else if (pickedItemDb.Properties?.Slots is not null && pickedItemDb.Properties.Slots.Any() && !itemIsOnGenerateModBlacklist)
            {
                var childItemsToAdd = botEquipmentModGenerator.GenerateModsForEquipment(
                    [item],
                    id,
                    pickedItemDb,
                    settings,
                    botEquipBlacklist
                );
                settings.Inventory.Items.AddRange(childItemsToAdd);
            }
            else
            {
                // No slots, add root item only
                settings.Inventory.Items.Add(item);
            }

            // Cache container ready for items to be added in
            if (_equipmentSlotsWithInventory.Contains(settings.RootEquipmentSlot))
            {
                botInventoryContainerService.AddEmptyContainerToBot(settings.BotId, settings.RootEquipmentSlot, item);
            }

            return true;
        }

        return false;
    }

    /// <summary>
    ///     Pick a recorded build for a gear item whose parts fit around what the bot already wears
    /// </summary>
    /// <param name="settings">Equipment generation settings</param>
    /// <param name="itemTpl">Gear item being generated</param>
    /// <returns>Chosen build, null when the item has none or none fit</returns>
    protected BotItemBuild? PickCompatibleEquipmentBuild(GenerateEquipmentProperties settings, MongoId itemTpl)
    {
        if (settings.EquipmentBuilds?.TryGetValue(itemTpl, out var builds) != true)
        {
            return null;
        }

        var compatible = builds.Where(build => botItemBuildHelper.IsBuildCompatible(build, settings.Inventory.Items)).ToList();

        return compatible.Count > 0 ? botItemBuildHelper.PickBuild(compatible) : null;
    }

    /// <summary>
    ///     Get all possible mods for item and filter down based on equipment blacklist from bot.json config
    /// </summary>
    /// <param name="itemTpl">Item mod pool is being retrieved and filtered</param>
    /// <param name="equipmentBlacklist">Blacklist to filter mod pool with</param>
    /// <returns>Filtered pool of mods</returns>
    public Dictionary<string, HashSet<MongoId>> GetFilteredDynamicModsForItem(
        MongoId itemTpl,
        Dictionary<string, HashSet<MongoId>> equipmentBlacklist
    )
    {
        var modPool = botEquipmentModPoolService.GetModsForGearSlot(itemTpl);

        return modPool.ToDictionary(
            kvp => kvp.Key,
            kvp =>
            {
                var (modSlot, modsForSlot) = kvp;

                if (!equipmentBlacklist.TryGetValue(modSlot, out var blacklistedMods))
                {
                    // No blacklist for slot, return all mods
                    return modsForSlot;
                }

                var filteredMods = modsForSlot.Where(mod => !blacklistedMods.Contains(mod)).ToHashSet();
                if (filteredMods.Count != 0)
                {
                    // There's at least one tpl remaining, send it
                    return filteredMods;
                }

                logger.Warning($"Filtering: '{modSlot}' resulted in 0 mods. Reverting to original set for slot");

                // Return original
                return modsForSlot;
            }
        );
    }

    /// <summary>
    ///     Work out what weapons bot should have equipped and add them to bot inventory
    /// </summary>
    /// <param name="botId">Bots unique identifier</param>
    /// <param name="templateInventory">bot/x.json data from db</param>
    /// <param name="equipmentChances">Chances bot can have equipment equipped</param>
    /// <param name="sessionId">Session id</param>
    /// <param name="botInventory">Inventory to add weapons to</param>
    /// <param name="botGenerationDetails">Details related to generating a bot</param>
    /// <param name="itemGenerationLimitsMinMax">Limits for items the bot can have</param>
    public void GenerateAndAddWeaponsToBot(
        MongoId botId,
        BotTypeInventory templateInventory,
        Chances equipmentChances,
        MongoId sessionId,
        BotBaseInventory botInventory,
        BotGenerationDetails botGenerationDetails,
        Generation itemGenerationLimitsMinMax
    )
    {
        var weaponSlotsToFill = GetDesiredWeaponsForBot(equipmentChances);
        foreach (var desiredWeapons in weaponSlotsToFill)
        // Add weapon to bot if true and bot json has something to put into the slot
        {
            if (desiredWeapons.ShouldSpawn && templateInventory.Equipment[desiredWeapons.Slot].Any())
            {
                AddWeaponAndMagazinesToInventory(
                    botId,
                    sessionId,
                    desiredWeapons,
                    templateInventory,
                    botInventory,
                    equipmentChances,
                    botGenerationDetails,
                    itemGenerationLimitsMinMax
                );
            }
        }
    }

    /// <summary>
    ///     Calculate if the bot should have weapons in Primary/Secondary/Holster slots
    /// </summary>
    /// <param name="equipmentChances">Chances bot has certain equipment</param>
    /// <returns>What slots bot should have weapons generated for</returns>
    public IEnumerable<DesiredWeapons> GetDesiredWeaponsForBot(Chances equipmentChances)
    {
        var shouldSpawnPrimary = randomUtil.GetChance100(equipmentChances.EquipmentChances["FirstPrimaryWeapon"]);
        return
        [
            new DesiredWeapons { Slot = EquipmentSlots.FirstPrimaryWeapon, ShouldSpawn = shouldSpawnPrimary },
            new DesiredWeapons
            {
                Slot = EquipmentSlots.SecondPrimaryWeapon,
                ShouldSpawn = shouldSpawnPrimary && randomUtil.GetChance100(equipmentChances.EquipmentChances["SecondPrimaryWeapon"]),
            },
            new DesiredWeapons
            {
                Slot = EquipmentSlots.Holster,
                ShouldSpawn = !shouldSpawnPrimary || randomUtil.GetChance100(equipmentChances.EquipmentChances["Holster"]), // No primary = force pistol
            },
        ];
    }

    /// <summary>
    ///     Take the round out of a magazine fed weapon's chamber when the role rolls an empty chamber
    /// </summary>
    /// <param name="weaponWithMods">Weapon and its children, changed in place</param>
    /// <param name="chamberWeights">Weights for 0 and 1 chambered rounds, null keeps the chamber loaded</param>
    protected void RemoveChamberedRound(List<Item> weaponWithMods, GenerationData? chamberWeights)
    {
        if (chamberWeights?.Weights is null || weaponWithMods.Count == 0)
        {
            return;
        }

        var weaponId = weaponWithMods[0].Id;
        var hasMagazine = weaponWithMods.Any(item => item.ParentId == weaponId && item.SlotId == "mod_magazine");
        if (!hasMagazine || weightedRandomHelper.GetWeightedValue(chamberWeights.Weights) > 0)
        {
            return;
        }

        weaponWithMods.RemoveAll(item => item.ParentId == weaponId && item.SlotId?.StartsWith("patron_in_weapon") == true);
    }

    /// <summary>
    ///     Add weapon + spare mags/ammo to bots inventory
    /// </summary>
    /// <param name="botId">Bots unique identifier</param>
    /// <param name="sessionId">Session id</param>
    /// <param name="weaponSlot">Weapon slot being generated</param>
    /// <param name="templateInventory">bot/x.json data from db</param>
    /// <param name="botInventory">Inventory to add weapon+mags/ammo to</param>
    /// <param name="equipmentChances">Chances bot can have equipment equipped</param>
    /// <param name="botGenerationDetails">Details related to generating a bot</param>
    /// <param name="itemGenerationWeights"></param>
    public void AddWeaponAndMagazinesToInventory(
        MongoId botId,
        MongoId sessionId,
        DesiredWeapons weaponSlot,
        BotTypeInventory templateInventory,
        BotBaseInventory botInventory,
        Chances equipmentChances,
        BotGenerationDetails botGenerationDetails,
        Generation itemGenerationWeights
    )
    {
        var generatedWeapon = botWeaponGenerator.GenerateRandomWeapon(
            sessionId,
            weaponSlot.Slot.ToString(),
            templateInventory,
            botGenerationDetails,
            botInventory.Equipment.Value,
            equipmentChances.WeaponModsChances
        );

        RemoveChamberedRound(generatedWeapon.Weapon, itemGenerationWeights.Items.ChamberedRounds?.GetValueOrDefault(weaponSlot.Slot.ToString()));
        botInventory.Items.AddRange(generatedWeapon.Weapon);

        var weaponTpl = generatedWeapon.Weapon[0].Template.ToString();
        var secureAmmoWeights =
            itemGenerationWeights.Items.SecureAmmoStacks?.GetValueOrDefault(weaponTpl)
            ?? itemGenerationWeights.Items.SecureAmmoStacks?.GetValueOrDefault(weaponSlot.Slot.ToString());
        int? secureAmmoStacks = secureAmmoWeights?.Weights is null ? null : (int)weightedRandomHelper.GetWeightedValue(secureAmmoWeights.Weights);

        botWeaponGenerator.AddExtraMagazinesToInventory(
            botId,
            generatedWeapon,
            itemGenerationWeights.Items.Magazines,
            botInventory,
            botGenerationDetails.RoleLowercase,
            secureAmmoStacks,
            itemGenerationWeights.Items.OrderByPlacement(
                weaponSlot.Slot.ToString(),
                [EquipmentSlots.TacticalVest, EquipmentSlots.Pockets],
                weightedRandomHelper
            ),
            GetLooseAmmo(itemGenerationWeights.Items, weaponSlot.Slot.ToString(), weaponTpl)
        );
    }

    /// <summary>
    ///     Draw the loose stacks of spare rounds a weapon in this slot carries
    /// </summary>
    /// <param name="weights">Generation weights of the bot</param>
    /// <param name="weaponSlot">Slot the weapon is in</param>
    /// <returns>Loose ammo to add, null when the bot type has no weights for the slot</returns>
    protected LooseAmmoGeneration? GetLooseAmmo(GenerationWeightingItems weights, string weaponSlot)
    {
        return GetLooseAmmo(weights, weaponSlot, null);
    }

    /// <summary>
    ///     Draw the loose stacks of spare rounds a weapon carries, from its own weights or those of its slot
    /// </summary>
    /// <param name="weights">Generation weights of the bot</param>
    /// <param name="weaponSlot">Slot the weapon is in</param>
    /// <param name="weaponTpl">Template of the weapon</param>
    /// <returns>Loose ammo to add, null when the bot type has no weights for the weapon or its slot</returns>
    protected LooseAmmoGeneration? GetLooseAmmo(GenerationWeightingItems weights, string weaponSlot, string? weaponTpl)
    {
        var stackWeights =
            (weaponTpl is null ? null : weights.LooseAmmoStacks?.GetValueOrDefault(weaponTpl))
            ?? weights.LooseAmmoStacks?.GetValueOrDefault(weaponSlot);
        if (stackWeights?.Weights is null)
        {
            return null;
        }

        return new LooseAmmoGeneration(
            (int)weightedRandomHelper.GetWeightedValue(stackWeights.Weights),
            weights.LooseAmmoStackSize ?? new MinMax<double>(0.33, 1),
            weights.OrderByPlacement($"looseAmmo/{weaponSlot}", [EquipmentSlots.TacticalVest, EquipmentSlots.Pockets], weightedRandomHelper)
        );
    }
}

public class DesiredWeapons
{
    public EquipmentSlots Slot { get; set; }

    public bool ShouldSpawn { get; set; }
}
