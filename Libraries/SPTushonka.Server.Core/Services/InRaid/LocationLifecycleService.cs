using Microsoft.Extensions.Logging;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Generators;
using SPTarkov.Server.Core.Generators.Bot;
using SPTarkov.Server.Core.Generators.Loot;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Helpers.Commerce;
using SPTarkov.Server.Core.Helpers.InRaid;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Helpers.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Match;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Eft.Quests;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Bot;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Cloners;

namespace SPTarkov.Server.Core.Services.InRaid;

[Injectable(InjectionType.Singleton)]
public class LocationLifecycleService(
    ISptLogger<LocationLifecycleService> logger,
    GlobalTable globalTable,
    TemplateTable templateTable,
    LocationTable locationTable,
    RewardHelper rewardHelper,
    TimeUtil timeUtil,
    ProfileHelper profileHelper,
    BackupService backupService,
    ProfileActivityService profileActivityService,
    BotNameService botNameService,
    ICloner cloner,
    LocationLootGenerator locationLootGenerator,
    ServerLocalisationService serverLocalisationService,
    BotLootCacheService botLootCacheService,
    LootGenerator lootGenerator,
    MailSendService mailSendService,
    TraderHelper traderHelper,
    RandomUtil randomUtil,
    InRaidHelper inRaidHelper,
    PlayerScavGenerator playerScavGenerator,
    SaveServer saveServer,
    HealthHelper healthHelper,
    PmcChatResponseService pmcChatResponseService,
    QuestHelper questHelper,
    StoryProgressHelper storyProgressHelper,
    TarcoinStoreService tarcoinStoreService,
    InsuranceService insuranceService,
    MatchBotDetailsCacheService matchBotDetailsCacheService,
    BtrDeliveryService btrDeliveryService,
    BattlePassDocumentLimitService battlePassDocumentLimitService,
    ProfileProgressService profileProgressService,
    LocationConfig locationConfig,
    InRaidConfig inRaidConfig,
    TraderConfig traderConfig,
    RagfairConfig ragfairConfig,
    HideoutConfig hideoutConfig,
    PmcConfig pmcConfig,
    LostOnDeathConfig lostOnDeathConfig,
    SeasonalEventConfig seasonalEventConfig
)
{
    protected const string Pmc = "pmc";
    protected const string Savage = "savage";
    protected const string Scav = "scav";

    /// <summary>
    /// Check player type for pmc or scav
    /// </summary>
    /// <param name="playerSide">string</param>
    /// <param name="sideCheck">What to check the bot against, default = PMC</param>
    /// <returns>bool</returns>
    protected internal bool IsSide(string playerSide, string sideCheck = Pmc)
    {
        return string.Equals(playerSide, sideCheck, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Handle client/match/local/start
    /// </summary>
    public async Task<StartLocalRaidResponseData> StartLocalRaidAsync(
        MongoId sessionId,
        StartLocalRaidRequestData request,
        CancellationToken cancellationToken = default
    )
    {
        // Backup the profile on raid start
        await backupService.InitializeAsync(cancellationToken);

        profileActivityService.SetInRaid(sessionId, true);
        logger.Debug($"Starting: {request.Location}");

        var playerProfile = profileHelper.GetFullProfile(sessionId);

        // Remove skill fatigue values
        ResetSkillPointsEarnedDuringRaid(
            IsSide(request.PlayerSide)
                ? playerProfile.CharacterData.PmcData.Skills.Common
                : playerProfile.CharacterData.ScavData.Skills.Common
        );

        var transitionType = TransitionType.NONE;

        if (request.TransitionType is TransitionType flags)
        {
            if (flags.HasFlag(TransitionType.COMMON))
            {
                transitionType = TransitionType.COMMON;
            }

            if (flags.HasFlag(TransitionType.EVENT))
            {
                transitionType = TransitionType.EVENT;
            }
        }

        // Raid is starting, adjust run times to reduce server load while player is in raid
        ragfairConfig.RunIntervalSeconds = ragfairConfig.RunIntervalValues.InRaid;
        hideoutConfig.RunIntervalSeconds = hideoutConfig.RunIntervalValues.InRaid;

        var location = GenerateLocationAndLoot(sessionId, request.Location, !request.ShouldSkipLootGeneration ?? true);

        // Remove the items the location lists from the profile, transits already removed them at the end of the previous raid
        if (profileProgressService.RemoveListedItems(playerProfile, request.Location))
        {
            await saveServer.SaveProfileAsync(sessionId, cancellationToken);
        }

        var isRundansActive = globalTable.Configuration.RunddansSettings.Active;

        if (transitionType == TransitionType.EVENT)
        {
            // Handle Runddans / Khorovod event
            if (isRundansActive && location.Transits is not null)
            {
                // Get whitelist for maps transits, event should have 1 only
                var matchingTransitWhitelist = seasonalEventConfig.KhorovodEventTransitWhitelist.GetValueOrDefault(
                    location.Id.ToLowerInvariant(),
                    []
                );

                foreach (var transits in location.Transits)
                {
                    // ActivateAfterSeconds sets the timer on the generator, events is needed because it is checked again in the client
                    // To enable certain stuff for the Khorovod event
                    if (matchingTransitWhitelist.Contains(transits.Id))
                    {
                        transits.ActivateAfterSeconds = 300;
                        transits.Events = true;
                    }
                    else
                    {
                        // Disable the other transits in this event, people are only allowed to transit to certain points
                        transits.IsActive = false;
                    }
                }
            }
        }

        var result = new StartLocalRaidResponseData
        {
            // PVE_OFFLINE_xxxxxxxx_27_06_2025_20_20_44
            ServerId = $"{request.Location}.{request.PlayerSide} {timeUtil.GetTimeStamp()}", // Only used for metrics in client
            ServerSettings = templateTable.LocationServices, // TODO - is this per map or global?
            Profile = new ProfileInsuredItems { InsuredItems = playerProfile.CharacterData.PmcData.InsuredItems },
            LocationLoot = location,
            TransitionType = transitionType,
            Transition = new Transition
            {
                TransitionType = transitionType,
                TransitionRaidId = new MongoId(),
                TransitionCount = 0,
                VisitedLocations = [],
            },
            ExcludedBosses = [],
        };

        // Only has value when transitioning into map from previous one
        if (request.Transition is not null)
        // TODO - why doesn't the raid after transit have any transit data?
        {
            result.Transition = request.Transition;
        }

        // Get data stored at end of previous raid (if any)
        var transitionData = profileActivityService.GetProfileActivityRaidData(sessionId)?.LocationTransit;

        if (transitionData is not null)
        {
            logger.Success($"Player: {sessionId} is in transit to {request.Location}");
            result.Transition.TransitionType = transitionType;
            result.Transition.TransitionRaidId = transitionData.TransitionRaidId;
            result.Transition.TransitionCount += 1;

            // Used by client to determine infil location - client adds the map player is transiting to later
            result.Transition.VisitedLocations.Add(transitionData.SptLastVisitedLocation);

            // Complete, clean up as no longer needed
            profileActivityService.GetProfileActivityRaidData(sessionId).LocationTransit = null;
        }

        // Apply changes from pmcConfig to bot hostility values
        AdjustBotHostilitySettings(result.LocationLoot);

        AdjustExtracts(request.PlayerSide, request.Location, result.LocationLoot);

        // Clear bot cache ready for bot generation call that occurs after this
        botNameService.ClearNameCache();

        // Handle Player Inventory Wiping checks for alt-f4 prevention
        HandlePreRaidInventoryChecks(request.PlayerSide, playerProfile.CharacterData.PmcData, sessionId);

        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);

        return result;
    }

    /// <summary>
    /// Handle Pre Raid checks Alt-F4 Prevention and player inventory wiping
    /// </summary>
    protected void HandlePreRaidInventoryChecks(string playerSide, PmcData pmcData, MongoId sessionId)
    {
        // If config enabled, remove players equipped items to prevent alt-F4 from persisting items
        if (!IsSide(playerSide) || !lostOnDeathConfig.WipeOnRaidStart)
        {
            return;
        }

        if (logger.IsLogEnabled(LogLevel.Debug))
        {
            logger.Debug("Wiping player inventory on raid start to prevent alt-f4");
        }

        inRaidHelper.DeleteInventory(pmcData, sessionId);
    }

    /// <summary>
    ///     Replace map exits with scav exits when player is scavving
    /// </summary>
    /// <param name="playerSide"> Players side (savage/usec/bear) </param>
    /// <param name="location"> ID of map being loaded </param>
    /// <param name="locationData"> Maps location base data </param>
    protected void AdjustExtracts(string playerSide, string location, LocationBase locationData)
    {
        var playerIsScav = IsSide(playerSide, Savage);
        if (!playerIsScav)
        {
            return;
        }

        // Get relevant extract data for map
        var mapExtracts = locationTable.GetLocation(location)?.AllExtracts;
        if (mapExtracts is null)
        {
            logger.Warning($"Unable to find map: {location} extract data, no adjustments made");

            return;
        }

        // Find only scav extracts and overwrite existing exits with them
        var scavExtracts = mapExtracts.Where(extract => IsSide(extract.Side, Scav));
        if (scavExtracts.Any())
        // Scav extracts found, use them
        {
            locationData.Exits = locationData.Exits.Union(scavExtracts);
        }
    }

    /// <summary>
    ///     Adjust the bot hostility values prior to entering a raid
    /// </summary>
    /// <param name="location"> Map to adjust values of </param>
    protected void AdjustBotHostilitySettings(LocationBase location)
    {
        foreach (var botId in pmcConfig.HostilitySettings)
        {
            var configHostilityChanges = pmcConfig.HostilitySettings[botId.Key];
            var locationBotHostilityDetails = location.BotLocationModifier.AdditionalHostilitySettings?.FirstOrDefault(botSettings =>
                string.Equals(botSettings.BotRole, botId.Key, StringComparison.OrdinalIgnoreCase)
            );

            // No matching bot in config, skip
            if (locationBotHostilityDetails is null)
            {
                logger.Warning($"No bot: {botId} hostility values found on: {location.Id}, can only edit existing. Skipping");

                continue;
            }

            // Add new permanent enemies if they don't already exist
            if (configHostilityChanges.AdditionalEnemyTypes is not null)
            {
                foreach (var enemyTypeToAdd in configHostilityChanges.AdditionalEnemyTypes)
                {
                    locationBotHostilityDetails.AlwaysEnemies.Add(enemyTypeToAdd);
                }
            }

            // Add/edit chance settings
            if (configHostilityChanges.ChancedEnemies is not null)
            {
                locationBotHostilityDetails.ChancedEnemies = [];
                foreach (var chanceDetailsToApply in configHostilityChanges.ChancedEnemies)
                {
                    var locationBotDetails = locationBotHostilityDetails.ChancedEnemies.FirstOrDefault(botChance =>
                        botChance.Role == chanceDetailsToApply.Role
                    );
                    if (locationBotDetails is not null)
                    // Existing
                    {
                        locationBotDetails.EnemyChance = chanceDetailsToApply.EnemyChance;
                    }
                    else
                    // Add new
                    {
                        locationBotHostilityDetails.ChancedEnemies.Add(chanceDetailsToApply);
                    }
                }
            }

            // Add new permanent friends if they don't already exist
            if (configHostilityChanges.AdditionalFriendlyTypes is not null)
            {
                locationBotHostilityDetails.AlwaysFriends = [];
                foreach (var friendlyTypeToAdd in configHostilityChanges.AdditionalFriendlyTypes)
                {
                    locationBotHostilityDetails.AlwaysFriends.Add(friendlyTypeToAdd);
                }
            }

            // Adjust vs bear hostility chance
            if (configHostilityChanges.BearEnemyChance is not null)
            {
                locationBotHostilityDetails.BearEnemyChance = configHostilityChanges.BearEnemyChance;
            }

            // Adjust vs usec hostility chance
            if (configHostilityChanges.UsecEnemyChance is not null)
            {
                locationBotHostilityDetails.UsecEnemyChance = configHostilityChanges.UsecEnemyChance;
            }

            // Adjust vs savage hostility chance
            if (configHostilityChanges.SavageEnemyChance is not null)
            {
                locationBotHostilityDetails.SavageEnemyChance = configHostilityChanges.SavageEnemyChance;
            }

            // Adjust vs scav hostility behaviour
            if (configHostilityChanges.SavagePlayerBehaviour is not null)
            {
                locationBotHostilityDetails.SavagePlayerBehaviour = configHostilityChanges.SavagePlayerBehaviour;
            }
        }
    }

    /// <summary>
    ///     Generate a maps base location (cloned) and loot
    /// </summary>
    /// <param name="sessionId"> Session/Player id </param>
    /// <param name="name"> Map name </param>
    /// <param name="generateLoot"> OPTIONAL - Should loot be generated for the map before being returned </param>
    /// <returns>LocationBase with loot</returns>
    public LocationBase GenerateLocationAndLoot(MongoId sessionId, string name, bool generateLoot = true)
    {
        var location = locationTable.GetLocation(name);
        var locationBaseClone = cloner.Clone(location.Base);

        // Update datetime property to now
        locationBaseClone.UnixDateTime = timeUtil.GetTimeStamp();

        // Don't generate loot for hideout
        if (string.Equals(name, "hideout", StringComparison.OrdinalIgnoreCase))
        {
            return locationBaseClone;
        }

        RollBossWaves(name, locationBaseClone);

        // Only requested base data, not loot
        if (!generateLoot)
        {
            return locationBaseClone;
        }

        // Generate loot for location
        locationBaseClone.Loot = locationLootGenerator.GenerateLocationLoot(name);

        return locationBaseClone;
    }

    /// <summary>
    ///     Give the raid one boss wave picked at random from each group of waves that replace each other on the map
    /// </summary>
    /// <param name="name">Map name</param>
    /// <param name="locationBase">Raid's copy of the map base</param>
    protected void RollBossWaves(string name, LocationBase locationBase)
    {
        if (!locationConfig.RolledBossWaves.TryGetValue(name.ToLowerInvariant(), out var groups))
        {
            return;
        }

        foreach (var group in groups.Where(group => group.Count > 0))
        {
            // Map data copied from a live raid carries whichever wave that raid rolled
            locationBase.BossLocationSpawn.RemoveAll(wave =>
                group.Any(alternative =>
                    alternative.BossName == wave.BossName && alternative.BossZone == wave.BossZone && alternative.TriggerId == wave.TriggerId
                )
            );
            locationBase.BossLocationSpawn.Add(cloner.Clone(randomUtil.GetArrayValue(group))!);
        }
    }

    private const string TutorialLocation = "sandbox_start";

    /// <summary>
    ///     Handle client/match/local/end
    /// </summary>
    public async Task EndLocalRaidAsync(MongoId sessionId, EndLocalRaidRequestData request, CancellationToken cancellationToken = default)
    {
        // Clear bot loot cache
        botLootCacheService.ClearCache();
        profileActivityService.SetInRaid(sessionId, false);

        var fullProfile = profileHelper.GetFullProfile(sessionId);
        var pmcProfile = fullProfile.CharacterData.PmcData;
        var scavProfile = fullProfile.CharacterData.ScavData;

        if (logger.IsLogEnabled(LogLevel.Debug))
        {
            logger.Debug($"Raid: {request.ServerId} outcome: {request.Results.Result}");
        }

        // Reset flea interval time to out-of-raid value
        ragfairConfig.RunIntervalSeconds = ragfairConfig.RunIntervalValues.OutOfRaid;
        hideoutConfig.RunIntervalSeconds = hideoutConfig.RunIntervalValues.OutOfRaid;

        // ServerId has various info stored in it, delimited by a period
        var serverDetails = request.ServerId.Split(".");

        var locationName = serverDetails[0].ToLowerInvariant();
        var isPmc = serverDetails[1].ToLowerInvariant().Contains("pmc");
        var isDead = request.Results.IsPlayerDead();
        var isTransfer = request.Results.IsMapToMapTransfer();
        var isSurvived = request.Results.IsPlayerSurvived();

        if (locationName == TutorialLocation)
        {
            fullProfile.SptData?.TutorialCompleted = true;

            // The raid runs on a throwaway profile, so what was picked up in it is not kept
            foreach (var templateId in profileHelper.MarkCompletableItemsFound(pmcProfile, inRaidConfig.TutorialCompletableItems).Keys)
            {
                pmcProfile.Encyclopedia ??= [];
                pmcProfile.Encyclopedia.TryAdd(templateId, false);
            }

            pmcProfile.Info.Experience = (pmcProfile.Info.Experience ?? 0) + inRaidConfig.TutorialExperience;
            pmcProfile.Info.Level = profileHelper.GetLevelFromExperience(pmcProfile.Info.Experience.Value);

            AddTutorialSkillPoints(pmcProfile);
            CompleteTutorialQuestConditions(pmcProfile);

            logger.Debug($"Tutorial finished for {sessionId}");

            return;
        }

        // Handle items transferred via BTR or transit to player mailbox
        btrDeliveryService.HandleItemTransferEvent(sessionId, request);

        // Player is moving between maps
        if (isTransfer && request.LocationTransit is not null)
        {
            // Manually store the map player just left
            request.LocationTransit.SptLastVisitedLocation = locationName;
            // TODO - Persist each players last visited location history over multiple transits, e.g. using InMemoryCacheService, need to take care to not let data get stored forever
            // Store transfer data for later use in `startLocalRaid()` when next raid starts
            request.LocationTransit.SptExitName = request.Results.ExitName;

            // Update raid data with new location data
            var profileActivityRaidData = profileActivityService.GetProfileActivityRaidData(sessionId);
            profileActivityRaidData.LocationTransit = request.LocationTransit;
            profileActivityRaidData.RaidConfiguration?.Location = locationName;
        }

        if (!isPmc)
        {
            await HandlePostRaidPlayerScavAsync(
                sessionId,
                pmcProfile,
                scavProfile,
                isDead,
                isTransfer,
                isSurvived,
                request,
                cancellationToken
            );

            return;
        }

        HandlePostRaidPmc(sessionId, fullProfile, scavProfile, isDead, isSurvived, isTransfer, request, locationName);

        // After death has cleared the inventory, so only what the player kept is deposited
        if (inRaidConfig.DepositTarcoinsOnRaidEnd)
        {
            await tarcoinStoreService.DepositCarriedTarcoinsAsync(sessionId, pmcProfile);
        }

        // Remove the items the next location lists before the client reloads the profile for the transit
        var transitDestination = isTransfer ? GetTransitDestination(request, locationName) : null;
        if (transitDestination is not null)
        {
            profileProgressService.RemoveListedItems(fullProfile, transitDestination);
        }

        // Handle car extracts
        if (request.Results.TookCarExtract(inRaidConfig.CarExtracts))
        {
            HandleCarExtract(request.Results.ExitName, pmcProfile, sessionId);
        }

        // Handle coop exit
        if (request.Results.TookCoopExtract(inRaidConfig.CoopExtracts) && traderConfig.Fence.CoopExtractGift.SendGift)
        {
            HandleCoopExtract(sessionId, pmcProfile, request.Results.ExitName);
            SendCoopTakenFenceMessage(sessionId);
        }

        // Save and backup the profile on raid end
        await saveServer.SaveProfileAsync(sessionId, cancellationToken);
        await backupService.InitializeAsync(cancellationToken);
    }

    /// <summary>
    ///     Raise the player's skills for finishing the tutorial, in place of what they trained in it
    /// </summary>
    /// <param name="pmcProfile">Pmc profile that finished the tutorial</param>
    public void AddTutorialSkillPoints(PmcData pmcProfile)
    {
        foreach (var skill in pmcProfile.Skills?.Common ?? [])
        {
            if (skill.Id != SkillTypes.BotReload)
            {
                skill.Progress += inRaidConfig.TutorialSkillPoints;
            }
        }
    }

    /// <summary>
    ///     Mark the objectives of the tutorial quest as done. The raid's own profile is thrown away, and the client
    ///     shows an objective the profile never recorded as failed once the quest is completed
    /// </summary>
    /// <param name="pmcProfile">Pmc profile that finished the tutorial</param>
    public void CompleteTutorialQuestConditions(PmcData pmcProfile)
    {
        var questId = new MongoId(globalTable.Configuration.Tutorial.TutorAutoStartQuestId);
        var profileQuest = pmcProfile.Quests?.FirstOrDefault(quest => quest.QId == questId);
        if (profileQuest is null || !templateTable.Quests.TryGetValue(questId, out var quest))
        {
            return;
        }

        profileQuest.CompletedConditions ??= [];
        foreach (var condition in quest.Conditions.AvailableForFinish)
        {
            var conditionId = condition.Id.ToString();
            if (!profileQuest.CompletedConditions.Contains(conditionId))
            {
                profileQuest.CompletedConditions.Add(conditionId);
            }
        }
    }

    /// <summary>
    ///     Get the location a transit leads to. A client whose transit controller is not the local one sends no
    ///     locationTransit, but its exit name is the transit point's name
    /// </summary>
    /// <param name="request">End raid request</param>
    /// <param name="locationName">Location the player left</param>
    /// <returns>Destination location id, null when the transit cannot be found</returns>
    protected string? GetTransitDestination(EndLocalRaidRequestData request, string locationName)
    {
        if (request.LocationTransit?.Location is not null)
        {
            return request.LocationTransit.Location;
        }

        return locationTable
            .GetLocation(locationName)
            ?.Base?.Transits?.FirstOrDefault(transit => transit.Name == request.Results?.ExitName)
            ?.Location;
    }

    /// <summary>
    /// After taking a COOP extract, send player a gift via mail
    /// </summary>
    /// <param name="sessionId">Player/Session id</param>
    protected void SendCoopTakenFenceMessage(MongoId sessionId)
    {
        // Generate randomised reward for taking coop extract
        var loot = lootGenerator.CreateRandomLoot(traderConfig.Fence.CoopExtractGift);

        var parentId = new MongoId();
        foreach (var itemAndChildren in loot)
        {
            // Set all root items parent to new id
            itemAndChildren.FirstOrDefault().ParentId = parentId;
        }

        // Flatten
        IEnumerable<Item> mailableLoot = [.. loot.SelectMany(x => x)];

        // Send message from fence giving player reward generated above
        mailSendService.SendLocalisedNpcMessageToPlayer(
            sessionId,
            Traders.FENCE,
            MessageType.MessageWithItems,
            randomUtil.GetArrayValue(traderConfig.Fence.CoopExtractGift.MessageLocaleIds),
            mailableLoot,
            timeUtil.GetHoursAsSeconds(traderConfig.Fence.CoopExtractGift.GiftExpiryHours)
        );
    }

    /// <summary>
    ///     Handle when a player extracts using a car - Add rep to fence
    /// </summary>
    /// <param name="extractName"> Name of the extract used </param>
    /// <param name="pmcData"> Player profile </param>
    /// <param name="sessionId"> Session ID </param>
    protected void HandleCarExtract(string extractName, PmcData pmcData, MongoId sessionId)
    {
        pmcData.CarExtractCounts?.TryAdd(extractName, 0);

        // Increment extract count value
        pmcData.CarExtractCounts[extractName] += 1;

        var newFenceStanding = GetFenceStandingAfterExtract(
            pmcData,
            inRaidConfig.CarExtractBaseStandingGain,
            pmcData.CarExtractCounts[extractName]
        );

        var fenceId = Traders.FENCE;
        pmcData.TradersInfo[fenceId].Standing = newFenceStanding;

        // Check if new standing has leveled up trader
        traderHelper.LevelUp(fenceId, pmcData);
        pmcData.TradersInfo[fenceId].LoyaltyLevel = Math.Max((int)pmcData.TradersInfo[fenceId].LoyaltyLevel, 1);

        logger.Debug($"Car extract: {extractName} used, total times taken: {pmcData.CarExtractCounts[extractName]}");

        // Copy updated fence rep values into scav profile to ensure consistency
        var scavData = profileHelper.GetScavProfile(sessionId);
        scavData.TradersInfo[fenceId].Standing = pmcData.TradersInfo[fenceId].Standing;
        scavData.TradersInfo[fenceId].LoyaltyLevel = pmcData.TradersInfo[fenceId].LoyaltyLevel;
    }

    /// <summary>
    ///     Handle when a player extracts using a coop extract - add rep to fence
    /// </summary>
    /// <param name="sessionId"> Session/player id </param>
    /// <param name="pmcData"> Player profile </param>
    /// <param name="extractName"> Name of extract taken </param>
    protected void HandleCoopExtract(MongoId sessionId, PmcData pmcData, string extractName)
    {
        pmcData.CoopExtractCounts?.TryAdd(extractName, 0);

        pmcData.CoopExtractCounts[extractName] += 1;

        var newFenceStanding = GetFenceStandingAfterExtract(
            pmcData,
            inRaidConfig.CoopExtractBaseStandingGain,
            pmcData.CoopExtractCounts[extractName]
        );

        var fenceId = Traders.FENCE;
        pmcData.TradersInfo[fenceId].Standing = newFenceStanding;

        // Check if new standing has leveled up trader
        traderHelper.LevelUp(fenceId, pmcData);
        pmcData.TradersInfo[fenceId].LoyaltyLevel = Math.Max((int)pmcData.TradersInfo[fenceId].LoyaltyLevel, 1);

        logger.Debug($"COOP extract: {extractName} used");

        // Copy updated fence rep values into scav profile to ensure consistency
        var scavData = profileHelper.GetScavProfile(sessionId);
        scavData.TradersInfo[fenceId].Standing = pmcData.TradersInfo[fenceId].Standing;
        scavData.TradersInfo[fenceId].LoyaltyLevel = pmcData.TradersInfo[fenceId].LoyaltyLevel;
    }

    /// <summary>
    ///     Get the fence rep gain from using a car or coop extract
    /// </summary>
    /// <param name="pmcData"> Profile </param>
    /// <param name="baseGain"> Amount gained for the first extract </param>
    /// <param name="extractCount"> Number of times extract was taken </param>
    /// <returns> Fence standing after taking extract </returns>
    protected double GetFenceStandingAfterExtract(PmcData pmcData, double baseGain, double extractCount)
    {
        var fenceId = Traders.FENCE;
        var fenceStanding = pmcData.TradersInfo[fenceId].Standing;

        // get standing after taking extract x times, x.xx format, gain from extract can be no smaller than 0.01
        fenceStanding += Math.Max(baseGain / extractCount, 0.01);

        // Ensure fence loyalty level is not above/below the range -7 to 15
        var fenceMax = traderConfig.Fence.PlayerRepMax;
        var fenceMin = traderConfig.Fence.PlayerRepMin;
        var newFenceStanding = Math.Clamp(fenceStanding.GetValueOrDefault(0), fenceMin, fenceMax);
        logger.Debug($"Old vs new fence standing: {pmcData.TradersInfo[fenceId].Standing}, {newFenceStanding}");

        return Math.Round(newFenceStanding, 2);
    }

    /// <summary>
    /// Perform post-raid profile changes
    /// </summary>
    /// <param name="sessionId">Player id</param>
    /// <param name="pmcProfile">Players PMC profile</param>
    /// <param name="scavProfile">Players scav profile</param>
    /// <param name="isDead">Did player die</param>
    /// <param name="isTransfer">Did player transfer to new map</param>
    /// <param name="isSurvived">DId player get 'survived' exit status</param>
    /// <param name="request">End raid request</param>
    /// <param name="cancellationToken">
    /// The <see cref="CancellationToken"/> that can be used to cancel the saving operation.
    /// </param>
    protected async Task HandlePostRaidPlayerScavAsync(
        MongoId sessionId,
        PmcData pmcProfile,
        PmcData scavProfile,
        bool isDead,
        bool isTransfer,
        bool isSurvived,
        EndLocalRaidRequestData request,
        CancellationToken cancellationToken = default
    )
    {
        var postRaidProfile = request.Results.Profile;

        battlePassDocumentLimitService.ConsumeRaidDocuments(pmcProfile, scavProfile, postRaidProfile);

        if (isTransfer || request.Results.Result == ExitStatus.RUNNER)
        {
            // Transfer over hp and effects - not necessary for runthroughs, but it causes no issues
            scavProfile.Health = postRaidProfile.Health;

            // Adjust limb hp and effects while transiting
            UpdateLimbValuesAfterTransit(scavProfile.Health);
        }

        // A scav keeps what it carried unless it died, which covers extracting, a runthrough and a transit
        // SetInventory clears the FiR status itself on an exit that does not earn it
        if (!isDead)
        {
            inRaidHelper.SetInventory(sessionId, scavProfile, postRaidProfile, isSurvived, isTransfer);

            if (inRaidConfig.DepositTarcoinsOnRaidEnd)
            {
                await tarcoinStoreService.DepositCarriedTarcoinsAsync(sessionId, scavProfile);
            }
        }

        scavProfile.Info.Level = postRaidProfile.Info.Level;
        scavProfile.Skills = postRaidProfile.Skills;
        scavProfile.Stats = postRaidProfile.Stats;
        scavProfile.Encyclopedia = postRaidProfile.Encyclopedia;
        scavProfile.TaskConditionCounters = postRaidProfile.TaskConditionCounters;
        scavProfile.SurvivorClass = postRaidProfile.SurvivorClass;

        // Scavs don't have achievements, but copy anyway
        scavProfile.Achievements = postRaidProfile.Achievements;

        scavProfile.Info.Experience = postRaidProfile.Info.Experience;

        ApplyTraderStandingAdjustments(scavProfile.TradersInfo, postRaidProfile.TradersInfo);

        // Clamp fence standing within -7 to 15 range
        var fenceMax = traderConfig.Fence.PlayerRepMax; // 15
        var fenceMin = traderConfig.Fence.PlayerRepMin; //-7
        if (!postRaidProfile.TradersInfo.TryGetValue(Traders.FENCE, out var postRaidFenceData))
        {
            logger.Error($"post raid fence data not found for: {sessionId}");
        }

        scavProfile.TradersInfo[Traders.FENCE].Standing = Math.Clamp(postRaidFenceData.Standing.Value, fenceMin, fenceMax);

        // Successful extract as scav, give some rep
        if (request.Results.IsPlayerSurvived() && scavProfile.TradersInfo[Traders.FENCE].Standing < fenceMax)
        {
            scavProfile.TradersInfo[Traders.FENCE].Standing += inRaidConfig.ScavExtractStandingGain;
        }

        // Copy scav fence values to PMC profile
        pmcProfile.TradersInfo[Traders.FENCE] = scavProfile.TradersInfo[Traders.FENCE];

        if (scavProfile.ProfileHasConditionCounters())
        // Scav quest progress needs to be moved to pmc so player can see it in menu / hand them in
        {
            MigrateScavQuestProgressToPmcProfile(scavProfile, pmcProfile);
        }

        // Must occur after encyclopedia updated
        MergePmcAndScavEncyclopedias(scavProfile, pmcProfile);

        // Scav died, regen scav loadout and reset timer
        if (isDead)
        {
            playerScavGenerator.Generate(sessionId);
        }

        // Update last played property
        pmcProfile.Info.LastTimePlayedAsSavage = timeUtil.GetTimeStamp();

        // Force a profile save
        await saveServer.SaveProfileAsync(sessionId, cancellationToken);
    }

    /// <summary>
    ///     Scav quest progress isn't transferred automatically from scav to pmc, we do this manually
    /// </summary>
    /// <param name="scavProfile"> Scav profile with quest progress post-raid </param>
    /// <param name="pmcProfile"> Server pmc profile to copy scav quest progress into </param>
    protected void MigrateScavQuestProgressToPmcProfile(PmcData scavProfile, PmcData pmcProfile)
    {
        foreach (var scavQuest in scavProfile.Quests)
        {
            var pmcQuest = pmcProfile.Quests.FirstOrDefault(quest => quest.QId == scavQuest.QId);
            if (pmcQuest is null)
            {
                logger.Warning(serverLocalisationService.GetText("inraid-unable_to_migrate_pmc_quest_not_found_in_profile", scavQuest.QId));
                continue;
            }

            // Get counters related to scav quest
            var matchingCounters = scavProfile.TaskConditionCounters.Where(counter => counter.Value.SourceId == scavQuest.QId);

            if (matchingCounters is null)
            {
                continue;
            }

            // insert scav quest counters into pmc profile
            foreach (var counter in matchingCounters)
            {
                pmcProfile.TaskConditionCounters[counter.Value.Id.Value] = counter.Value;
            }

            // Find Matching PMC Quest
            // Update Status and StatusTimer properties
            pmcQuest.Status = scavQuest.Status;
            pmcQuest.StatusTimers = scavQuest.StatusTimers;
        }
    }

    /// <summary>
    /// Slightly fix broken limbs and remove effects
    /// </summary>
    /// <param name="profileHealth">Profile health data to adjust</param>
    protected void UpdateLimbValuesAfterTransit(BotBaseHealth? profileHealth)
    {
        var transitSettings = locationConfig.TransitSettings;
        if (transitSettings == null)
        {
            logger.Warning("Unable to find: _locationConfig.TransitSettings");

            return;
        }

        // Check each body part
        foreach (var (_, hpValues) in profileHealth.BodyParts)
        {
            if (transitSettings.AdjustLimbHealthPoints.GetValueOrDefault() && hpValues.Health.Minimum <= 0)
            {
                // Limb has been destroyed, reset
                hpValues.Health.Current = randomUtil.GetPercentOfValue(
                    transitSettings.LimbHealPercent.GetValueOrDefault(30),
                    hpValues.Health.Maximum.Value
                );
            }

            if (!(hpValues.Effects?.Count > 0))
            {
                // No effects on limb, skip
                continue;
            }

            // Limb has effects, check for blacklisted values and remove
            var keysToRemove = hpValues.Effects.Keys.Where(key => transitSettings.EffectsToRemove.Contains(key)).ToHashSet();

            foreach (var key in keysToRemove)
            {
                hpValues.Effects.Remove(key);
            }
        }
    }

    /// <summary>
    ///     Handles PMC Profile after the raid
    /// </summary>
    /// <param name="sessionId"> Player id </param>
    /// <param name="fullServerProfile"> Pmc profile from server</param>
    /// <param name="scavProfile"> Scav profile </param>
    /// <param name="isDead"> Player died/got left behind in raid </param>
    /// <param name="isSurvived"> Not same as opposite of `isDead`, specific status </param>
    /// <param name="isTransfer"> Player transferred to another map </param>
    /// <param name="request"> Client request data </param>
    /// <param name="locationName"> Current finished Raid location </param>
    protected void HandlePostRaidPmc(
        MongoId sessionId,
        SptProfile fullServerProfile,
        PmcData scavProfile,
        bool isDead,
        bool isSurvived,
        bool isTransfer,
        EndLocalRaidRequestData request,
        string locationName
    )
    {
        var serverPmcProfile = fullServerProfile.CharacterData.PmcData;
        var postRaidProfile = request.Results.Profile;
        var preRaidProfileQuestDataClone = cloner.Clone(serverPmcProfile.Quests);

        // MUST occur BEFORE inventory actions (setInventory()) occur
        // Player died, get quest items they lost for use later
        var lostQuestItems = postRaidProfile.GetQuestItemsInProfile();

        battlePassDocumentLimitService.ConsumeRaidDocuments(serverPmcProfile, serverPmcProfile, postRaidProfile);

        // Some locations (e.g. Terminal) limit what is saved from the raid
        var options = profileProgressService.GetOptions(locationName);
        var saveItems = options?.SaveItems ?? true;
        var saveHealth = options?.SaveHealth ?? true;

        // MUST occur BEFORE SetInventory() replaces the pre-raid items
        var lostLightkeeperAccess = IsTransmitterWiped(serverPmcProfile.Inventory.Items, postRaidProfile.Inventory.Items);

        // Update inventory
        if (saveItems)
        {
            inRaidHelper.SetInventory(sessionId, serverPmcProfile, postRaidProfile, isSurvived, isTransfer);
        }

        serverPmcProfile.Info.Level = postRaidProfile.Info.Level;
        if (options?.SaveSkill ?? true)
        {
            serverPmcProfile.Skills = postRaidProfile.Skills;
        }

        if (options?.SaveStatistics ?? true)
        {
            serverPmcProfile.Stats.Eft = postRaidProfile.Stats.Eft;
        }

        if (options?.SaveEncyclopedia ?? true)
        {
            serverPmcProfile.Encyclopedia = postRaidProfile.Encyclopedia;
        }
        serverPmcProfile.TaskConditionCounters = postRaidProfile.TaskConditionCounters;
        serverPmcProfile.CompletableItems = postRaidProfile.CompletableItems;
        if (saveItems)
        {
            profileHelper.RemoveFoundCompletableItems(serverPmcProfile);
        }

        MergeQuestNotes(serverPmcProfile, postRaidProfile);
        serverPmcProfile.SurvivorClass = postRaidProfile.SurvivorClass;

        // MUST occur prior to profile achievements being overwritten by post-raid achievements
        var postRaidAchievements = KeepListedAchievements(
            serverPmcProfile.Achievements,
            postRaidProfile.Achievements,
            options?.SaveAchievementList
        );
        ProcessAchievementRewards(fullServerProfile, postRaidAchievements);

        // MUST occur AFTER ProcessAchievementRewards()
        serverPmcProfile.Achievements = postRaidAchievements;

        serverPmcProfile.Quests = ProcessPostRaidQuests(
            KeepListedQuests(serverPmcProfile.Quests, postRaidProfile.Quests ?? [], options?.SaveQuestList)
        );

        // Before any quest rewards below, which may set variables of their own
        MergeRaidVariables(serverPmcProfile, postRaidProfile);

        // MUST occur AFTER processPostRaidQuests()
        CompleteQuestsFinishedInRaid(sessionId, postRaidProfile.Quests, preRaidProfileQuestDataClone, serverPmcProfile);

        serverPmcProfile.WishList = postRaidProfile.WishList;

        serverPmcProfile.Info.Experience = postRaidProfile.Info.Experience;

        ApplyTraderStandingAdjustments(serverPmcProfile.TradersInfo, postRaidProfile.TradersInfo);

        // MUST occur AFTER ApplyTraderStandingAdjustments(). The client still sends the old Lightkeeper standing
        if (lostLightkeeperAccess && serverPmcProfile.TradersInfo.TryGetValue(Traders.LIGHTHOUSEKEEPER, out var lightkeeper))
        {
            lightkeeper.Standing = 0;
        }

        // Must occur AFTER experience is set and stats copied over
        serverPmcProfile.Stats.Eft.TotalSessionExperience = 0;

        // After experience and standing are copied, so the rewards land on top of them
        ApplyStartRewardsOfQuestsStartedInRaid(postRaidProfile.Quests, preRaidProfileQuestDataClone, serverPmcProfile);

        var fenceId = Traders.FENCE;

        // Clamp fence standing
        var fenceMax = traderConfig.Fence.PlayerRepMax; // 15
        var fenceMin = traderConfig.Fence.PlayerRepMin; //-7

        serverPmcProfile.TradersInfo[fenceId].Standing = Math.Clamp(
            postRaidProfile.TradersInfo[fenceId].Standing ?? 0d,
            fenceMin,
            fenceMax
        );

        // Copy fence values to Scav
        scavProfile.TradersInfo[fenceId] = serverPmcProfile.TradersInfo[fenceId];

        // MUST occur AFTER encyclopedia updated
        MergePmcAndScavEncyclopedias(serverPmcProfile, scavProfile);

        // Handle temp, hydration, limb hp/effects
        if (saveHealth)
        {
            healthHelper.ApplyHealthChangesToProfile(serverPmcProfile, postRaidProfile.Health, isDead);
        }

        if (isTransfer && saveHealth)
        {
            // Adjust limb hp and effects while transiting
            UpdateLimbValuesAfterTransit(serverPmcProfile.Health);
        }

        // This must occur _BEFORE_ `deleteInventory`, as that method clears insured items
        HandleInsuredItemLostEvent(sessionId, serverPmcProfile, request, locationName);

        if (isDead)
        {
            if (saveItems && lostQuestItems.Any())
            // MUST occur AFTER quests have post raid quest data has been merged "processPostRaidQuests()"
            // Player is dead + had quest items, check and fix any broken find item quests
            {
                CheckForAndFixPickupQuestsAfterDeath(sessionId, lostQuestItems, serverPmcProfile.Quests);
            }

            if (postRaidProfile.Stats.Eft.Aggressor is not null)
            {
                // get the aggressor ID from the client request body
                postRaidProfile.Stats.Eft.Aggressor.ProfileId = request.Results.KillerId;
                pmcChatResponseService.SendKillerResponse(sessionId, serverPmcProfile, postRaidProfile.Stats.Eft.Aggressor);
            }

            if (saveItems)
            {
                inRaidHelper.DeleteInventory(serverPmcProfile, sessionId);
                serverPmcProfile.RemoveFiRStatusFromItemsInContainer("SecuredContainer");
            }
        }

        // Must occur AFTER killer messages have been sent
        matchBotDetailsCacheService.ClearCache();

        var roles = new HashSet<string> { "pmcbear", "pmcusec" };

        var victims = postRaidProfile.Stats.Eft.Victims.Where(victim => roles.Contains(victim.Role.ToLowerInvariant()));
        if (victims is not null && victims.Any())
        // Player killed PMCs, send some mail responses to them
        {
            pmcChatResponseService.SendVictimResponse(sessionId, victims, serverPmcProfile);
        }
    }

    /// <summary>
    ///     Merge quest notes and read quest data from the post-raid profile into the server profile
    ///     A note flagged as read on either profile stays read
    /// </summary>
    /// <param name="serverPmcProfile">Profile to update</param>
    /// <param name="postRaidProfile">Profile sent by the client at the end of the raid</param>
    public static void MergeQuestNotes(PmcData serverPmcProfile, PmcData postRaidProfile)
    {
        serverPmcProfile.QuestNotes ??= [];
        foreach (var (noteId, read) in postRaidProfile.QuestNotes ?? [])
        {
            serverPmcProfile.QuestNotes[noteId] = read || serverPmcProfile.QuestNotes.GetValueOrDefault(noteId);
        }

        serverPmcProfile.ReadQuestData ??= [];
        foreach (var questDataId in postRaidProfile.ReadQuestData ?? [])
        {
            if (!serverPmcProfile.ReadQuestData.Contains(questDataId))
            {
                serverPmcProfile.ReadQuestData.Add(questDataId);
            }
        }
    }

    /// <summary>
    ///     Take the story variables from the post-raid profile and keep the ones only the server profile holds.
    ///     A quest completed or started during the raid sets its variables on the server profile alone
    /// </summary>
    /// <param name="serverPmcProfile">Profile to update</param>
    /// <param name="postRaidProfile">Profile sent by the client at the end of the raid</param>
    public static void MergeRaidVariables(PmcData serverPmcProfile, PmcData postRaidProfile)
    {
        if (postRaidProfile.Variables is null)
        {
            return;
        }

        Dictionary<MongoId, int> merged = new(postRaidProfile.Variables);
        foreach (var (variableId, value) in serverPmcProfile.Variables ?? [])
        {
            merged.TryAdd(variableId, value);
        }

        serverPmcProfile.Variables = merged;
    }

    /// <summary>
    ///     Get the achievements to store after a raid, only the listed achievements are taken from the post-raid profile
    ///     All post-raid achievements are used when the location has no list
    /// </summary>
    /// <param name="current">Achievements on the server profile</param>
    /// <param name="postRaid">Achievements from the post-raid profile</param>
    /// <param name="listed">Achievements the location allows to be saved</param>
    /// <returns>Achievements to store</returns>
    protected static Dictionary<MongoId, long>? KeepListedAchievements(
        Dictionary<MongoId, long>? current,
        Dictionary<MongoId, long>? postRaid,
        IEnumerable<ProfileProgressAchievementId>? listed
    )
    {
        if (listed is null || postRaid is null)
        {
            return postRaid;
        }

        var result = new Dictionary<MongoId, long>(current ?? []);
        foreach (var entry in listed)
        {
            if (entry.AchievementId is null)
            {
                continue;
            }

            var id = new MongoId(entry.AchievementId);
            if (postRaid.TryGetValue(id, out var time))
            {
                result[id] = time;
            }
        }

        return result;
    }

    /// <summary>
    ///     Get the quests to store after a raid, only the listed quests are taken from the post-raid profile
    ///     All post-raid quests are used when the location has no list
    /// </summary>
    /// <param name="current">Quests on the server profile</param>
    /// <param name="postRaid">Quests from the post-raid profile</param>
    /// <param name="listed">Quests the location allows to be saved</param>
    /// <returns>Quests to store</returns>
    protected static List<QuestStatus> KeepListedQuests(
        List<QuestStatus>? current,
        List<QuestStatus> postRaid,
        IEnumerable<ProfileProgressQuestId>? listed
    )
    {
        if (listed is null)
        {
            return postRaid;
        }

        var ids = listed.Where(entry => entry.QuestId is not null).Select(entry => new MongoId(entry.QuestId!)).ToHashSet();
        var kept = (current ?? []).Where(quest => !ids.Contains(quest.QId)).ToList();
        kept.AddRange(postRaid.Where(quest => ids.Contains(quest.QId)));

        return kept;
    }

    /// <summary>
    ///     On death Quest items are lost, the client does not clean up completed conditions for picking up those quest items,
    ///     If the completed conditions remain in the profile the player is unable to pick the item up again
    /// </summary>
    /// <param name="sessionId"> Session ID </param>
    /// <param name="lostQuestItems"> Quest items lost on player death </param>
    /// <param name="profileQuests"> Quest status data from player profile </param>
    protected void CheckForAndFixPickupQuestsAfterDeath(
        MongoId sessionId,
        IEnumerable<Item> lostQuestItems,
        IEnumerable<QuestStatus> profileQuests
    )
    {
        // Exclude completed quests
        var activeQuestIdsInProfile = profileQuests
            .Where(quest => quest.Status is not QuestStatusEnum.AvailableForStart and not QuestStatusEnum.Success)
            .Select(status => status.QId)
            .ToHashSet();

        // Get db details of quests we found above
        var questDb = templateTable.Quests.Values.Where(quest => activeQuestIdsInProfile.Contains(quest.Id));

        foreach (var lostItem in lostQuestItems)
        {
            var matchingConditionId = string.Empty;
            // Find a quest that has a FindItem condition that has the list items tpl as a target
            var matchingQuests = questDb
                .Where(quest =>
                {
                    var matchingCondition = quest.Conditions.AvailableForFinish.FirstOrDefault(questCondition =>
                        questCondition.ConditionType == "FindItem"
                        && (questCondition.Target.IsList ? questCondition.Target.List : [questCondition.Target.Item]).Contains(
                            lostItem.Template
                        )
                    );
                    if (matchingCondition is null)
                    // Quest doesnt have a matching condition
                    {
                        return false;
                    }

                    // We found a condition, save id for later
                    matchingConditionId = matchingCondition.Id;
                    return true;
                })
                .ToList();

            // Notes and tapes picked up in raid share the quest item container but no quest needs them found
            if (matchingQuests.Count == 0)
            {
                continue;
            }

            // Fail if multiple were found
            if (matchingQuests.Count > 1)
            {
                logger.Error($"Unable to fix quest item: {lostItem}, {matchingQuests.Count} matching quests found, expected 1");

                continue;
            }

            var matchingQuest = matchingQuests[0];
            // We have a match, remove the condition id from profile to reset progress and let player pick item up again
            var profileQuestToUpdate = profileQuests.FirstOrDefault(questStatus => questStatus.QId == matchingQuest.Id);
            if (profileQuestToUpdate is null)
            // Profile doesn't have a matching quest
            {
                continue;
            }

            // Filter out the matching condition we found
            profileQuestToUpdate.CompletedConditions = profileQuestToUpdate
                .CompletedConditions.Where(conditionId => conditionId != matchingConditionId)
                .ToList();
        }
    }

    /// <summary>
    ///     Run quests the raid finished through the server's `CompleteQuest`, so rewards apply and the quests their
    ///     completion fails are failed. Lightkeeper quests come back completed without rewards. Hidden instant
    ///     quests, such as the starters of a story chapter's routes, come back only finishable
    /// </summary>
    /// <param name="sessionId"> Session ID </param>
    /// <param name="postRaidQuests"> Quest statuses post-raid </param>
    /// <param name="preRaidQuests"> Quest statuses pre-raid </param>
    /// <param name="pmcProfile"> Players profile </param>
    protected void CompleteQuestsFinishedInRaid(
        MongoId sessionId,
        List<QuestStatus> postRaidQuests,
        List<QuestStatus> preRaidQuests,
        PmcData pmcProfile
    )
    {
        var finishedInRaid = postRaidQuests
            .Where(postRaidQuest =>
            {
                if (!templateTable.Quests.TryGetValue(postRaidQuest.QId, out var quest))
                {
                    return false;
                }

                // The client hands a visible instant quest in itself after the raid, a hidden one has nothing to hand in at
                var hiddenInstant = quest.InstantComplete && quest.NotDisplayedQuest == true;
                if (hiddenInstant && postRaidQuest.Status == QuestStatusEnum.AvailableForFinish)
                {
                    return true;
                }

                var completedThisRaid =
                    postRaidQuest.Status == QuestStatusEnum.Success
                    && !preRaidQuests.Any(preRaidQuest =>
                        preRaidQuest.QId == postRaidQuest.QId && preRaidQuest.Status == QuestStatusEnum.Success
                    );

                return completedThisRaid && (hiddenInstant || quest.TraderId == Traders.LIGHTHOUSEKEEPER);
            })
            .ToList();

        foreach (var questToComplete in finishedInRaid)
        {
            questHelper.CompleteQuest(
                pmcProfile,
                new CompleteQuestRequestData
                {
                    Action = "CompleteQuest",
                    QuestId = questToComplete.QId,
                    RemoveExcessItems = false,
                },
                sessionId
            );
        }
    }

    /// <summary>
    ///     Give the Started rewards of quests the raid started, a chapter or task begun by reading a note or tape.
    ///     No trader accept ran for them, so their start variables and unlocks were never applied
    /// </summary>
    /// <param name="postRaidQuests">Quest statuses the client sent back</param>
    /// <param name="preRaidQuests">Quest statuses before the raid</param>
    /// <param name="pmcProfile">Server profile</param>
    protected void ApplyStartRewardsOfQuestsStartedInRaid(
        List<QuestStatus>? postRaidQuests,
        List<QuestStatus> preRaidQuests,
        PmcData pmcProfile
    )
    {
        var startedBefore = preRaidQuests
            .Where(quest => quest.Status is not (QuestStatusEnum.Locked or QuestStatusEnum.AvailableForStart))
            .Select(quest => quest.QId)
            .ToHashSet();

        foreach (var quest in postRaidQuests ?? [])
        {
            if (
                quest.Status is QuestStatusEnum.Started or QuestStatusEnum.AvailableForFinish or QuestStatusEnum.Success
                && !startedBefore.Contains(quest.QId)
            )
            {
                storyProgressHelper.ApplyAutoStartRewards(pmcProfile, quest.QId);
            }
        }
    }

    /// <summary>
    ///     Convert post-raid quests into correct format.
    ///     Quest status comes back as a string version of the enum `Success`, not the expected value of 1.
    /// </summary>
    /// <param name="questsToProcess"> Quests data from client </param>
    /// <returns> List of adjusted QuestStatus post-raid </returns>
    protected internal List<QuestStatus> ProcessPostRaidQuests(List<QuestStatus> questsToProcess)
    {
        // The client sends its whole quest book, including quests it only evaluated as Locked
        // A quest it sends more than once would stay duplicated in the profile, keep the first record as the server reads that one
        questsToProcess = questsToProcess.Where(quest => quest.Status != QuestStatusEnum.Locked).DistinctBy(quest => quest.QId).ToList();

        var failedQuests = questsToProcess.Where(quest => quest.Status == QuestStatusEnum.MarkedAsFailed);
        foreach (var failedQuest in failedQuests)
        {
            if (!templateTable.Quests.TryGetValue(failedQuest.QId, out var dbQuest))
            {
                continue;
            }

            // Handle this somewhat close to QuestClass.SetStatus in the client
            failedQuest.Status = dbQuest.Restartable ? QuestStatusEnum.FailRestartable : QuestStatusEnum.Fail;
        }

        return questsToProcess;
    }

    /// <summary>
    ///     Adjust server trader settings if they differ from data sent by client
    /// </summary>
    /// <param name="tradersServerProfile"> Server </param>
    /// <param name="tradersClientProfile"> Client </param>
    protected void ApplyTraderStandingAdjustments(
        Dictionary<MongoId, TraderInfo>? tradersServerProfile,
        Dictionary<MongoId, TraderInfo>? tradersClientProfile
    )
    {
        foreach (var traderId in tradersClientProfile)
        {
            var serverProfileTrader = tradersServerProfile.FirstOrDefault(x => x.Key == traderId.Key).Value;
            var clientProfileTrader = tradersClientProfile.FirstOrDefault(x => x.Key == traderId.Key).Value;
            if (serverProfileTrader is null || clientProfileTrader is null)
            {
                continue;
            }

            if (clientProfileTrader.Standing != serverProfileTrader.Standing)
            // Difference found, update server profile with values from client profile
            {
                tradersServerProfile[traderId.Key].Standing = clientProfileTrader.Standing;
            }
        }
    }

    /// <summary>
    ///     Check whether Lightkeeper's transmitter lost its encoding in raid, which is how the client revokes access to the trader
    /// </summary>
    /// <param name="preRaidItems"> Inventory items before the raid </param>
    /// <param name="postRaidItems"> Inventory items after the raid </param>
    /// <returns> True if an encoded transmitter came back without its encoding </returns>
    public bool IsTransmitterWiped(List<Item> preRaidItems, List<Item> postRaidItems)
    {
        foreach (var preRaidItem in preRaidItems)
        {
            if (
                preRaidItem.Template != ItemTpl.RADIOTRANSMITTER_DIGITAL_SECURE_DSP_RADIO_TRANSMITTER
                || preRaidItem.Upd?.RecodableComponent?.IsEncoded != true
            )
            {
                continue;
            }

            foreach (var postRaidItem in postRaidItems)
            {
                if (postRaidItem.Id == preRaidItem.Id && postRaidItem.Upd?.RecodableComponent?.IsEncoded != true)
                {
                    return true;
                }
            }
        }

        return false;
    }

    protected void HandleInsuredItemLostEvent(
        MongoId sessionId,
        PmcData preRaidPmcProfile,
        EndLocalRaidRequestData request,
        string locationName
    )
    {
        if (request.LostInsuredItems is not null && request.LostInsuredItems.Any())
        {
            var mappedItems = insuranceService.MapInsuredItemsToTrader(sessionId, request.LostInsuredItems, preRaidPmcProfile);

            // Is possible to have items in lostInsuredItems but removed before reaching mappedItems
            if (mappedItems.Count == 0)
            {
                return;
            }

            insuranceService.StoreGearLostInRaidToSendLater(sessionId, mappedItems);

            insuranceService.StartPostRaidInsuranceLostProcess(preRaidPmcProfile, sessionId, locationName);
        }
    }

    /// <summary>
    ///     Reset the skill points earned in a raid to 0, ready for next raid
    /// </summary>
    /// <param name="commonSkills"> Profile common skills to update </param>
    protected void ResetSkillPointsEarnedDuringRaid(IEnumerable<CommonSkill> commonSkills)
    {
        foreach (var skill in commonSkills)
        {
            skill.PointsEarnedDuringSession = 0;
        }
    }

    /// <summary>
    ///     Merge two dictionaries together.
    ///     Prioritise pair that has true as a value
    /// </summary>
    /// <param name="primary"> Main dictionary </param>
    /// <param name="secondary"> Secondary dictionary </param>
    protected void MergePmcAndScavEncyclopedias(PmcData primary, PmcData secondary)
    {
        var mergedDicts = primary
            .Encyclopedia?.UnionBy(secondary.Encyclopedia, kvp => kvp.Key)
            .GroupBy(kvp => kvp.Key)
            .ToDictionary(g => g.Key, g => g.Any(kvp => kvp.Value));

        primary.Encyclopedia = mergedDicts;
        secondary.Encyclopedia = mergedDicts;
    }

    /// <summary>
    ///     Check for and add any rewards found via the gained achievements this raid
    /// </summary>
    /// <param name="fullProfile"> Profile to add customisations to </param>
    /// <param name="postRaidAchievements"> All profile achievements at the end of a raid </param>
    protected void ProcessAchievementRewards(SptProfile fullProfile, Dictionary<MongoId, long>? postRaidAchievements)
    {
        var sessionId = fullProfile.ProfileInfo.ProfileId;
        var pmcProfile = fullProfile.CharacterData.PmcData;
        var preRaidAchievementIds = fullProfile.CharacterData.PmcData.Achievements;
        var postRaidAchievementIds = postRaidAchievements;
        var achievementIdsAcquiredThisRaid = postRaidAchievementIds.Where(id => !preRaidAchievementIds.Contains(id));

        // Get achievement data from db
        var achievementsDb = templateTable.Achievements;

        // Map the achievement ids player obtained in raid with matching achievement data from db
        var achievements = achievementIdsAcquiredThisRaid.Select(achievementId =>
            achievementsDb.FirstOrDefault(achievementDb => achievementDb.Id == achievementId.Key)
        );
        if (achievements is null)
        // No achievements found
        {
            return;
        }

        foreach (var achievement in achievements)
        {
            var rewardItems = rewardHelper.ApplyRewards(
                achievement.Rewards,
                CustomisationSource.ACHIEVEMENT,
                fullProfile,
                pmcProfile,
                achievement.Id
            );

            if (rewardItems?.Count > 0)
            {
                mailSendService.SendLocalisedSystemMessageToPlayer(
                    sessionId.Value,
                    "670547bb5fa0b1a7c30d5836 0",
                    rewardItems,
                    [],
                    timeUtil.GetHoursAsSeconds(24 * 7)
                );
            }
        }
    }
}
