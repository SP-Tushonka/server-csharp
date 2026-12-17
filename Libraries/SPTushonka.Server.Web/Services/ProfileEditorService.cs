using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Commerce;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Helpers.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Eft.Quests;
using SPTarkov.Server.Core.Models.Eft.Ws;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Routers;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Servers.Ws;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Web.Models.Profiles;
using SPTarkov.Server.Web.Utils;

namespace SPTarkov.Server.Web.Services;

/// <summary>
///     Builds edit models for SIC profile editing and writes back only what the admin changed
/// </summary>
[Injectable(InjectionType.Singleton)]
public class ProfileEditorService(
    SaveServer saveServer,
    ProfileHelper profileHelper,
    SptWebSocketConnectionHandler webSocketConnectionHandler,
    ProfileActivityService profileActivityService,
    NotificationSendHelper notificationSendHelper,
    QuestHelper questHelper,
    QuestReachService questReachService,
    QuestVariableHelper questVariableHelper,
    TraderHelper traderHelper,
    HideoutController hideoutController,
    EventOutputHolder eventOutputHolder,
    PrestigeHelper prestigeHelper,
    RewardHelper rewardHelper,
    TemplateTable templateTable,
    HideoutTable hideoutTable,
    GlobalTable globalTable,
    TradersTable tradersTable,
    LocaleService localeService,
    QuestCatalogService questCatalogService
)
{
    public const int MaxSkillLevel = 51;
    public const int MaxNicknameLength = 15;

    // They only hand out story tasks and sell nothing
    private static readonly HashSet<MongoId> StoryTraders =
    [
        Traders.STORYLINE,
        Traders.KERMAN,
        Traders.VOEVODA,
        Traders.TARAN,
        Traders.RADIO_STATION,
        Traders.SCIENTIST,
        new("6864e812f9fe664cb8b8e152"),
    ];

    public int MaxCharacterLevel
    {
        get { return globalTable.Configuration.Exp.Level.ExperienceTable.Length; }
    }

    /// <summary>
    ///     Check whether the player has the game open. A running game can overwrite edits made here
    /// </summary>
    /// <param name="profileId">Profile to check</param>
    /// <returns>True while the game is running</returns>
    public bool IsOnline(MongoId profileId)
    {
        // The game holds its notification socket open for as long as it runs
        return webSocketConnectionHandler.IsWebSocketConnected(profileId);
    }

    /// <summary>
    ///     Check whether the player is in a raid. The raid end overwrites edits to XP, skills and traders
    /// </summary>
    /// <param name="profileId">Profile to check</param>
    /// <returns>True while the player is in a raid</returns>
    public bool IsInRaid(MongoId profileId)
    {
        // A client that crashed mid raid stays flagged, so the game has to be running too
        return IsOnline(profileId) && profileActivityService.IsInRaid(profileId);
    }

    public ProfileEditModel BuildEditModel(MongoId profileId)
    {
        var profile = saveServer.GetProfile(profileId);
        var pmc = profile.CharacterData?.PmcData;
        var pmcInfo = pmc?.Info;

        return new ProfileEditModel
        {
            Id = profileId.ToString(),
            Username = profile.ProfileInfo?.Username ?? string.Empty,
            PmcNickname = pmcInfo?.Nickname ?? string.Empty,
            PmcLevel = pmcInfo?.Level,
            PmcExperience = pmcInfo?.Experience,
            HasCharacter = !string.IsNullOrWhiteSpace(pmcInfo?.Nickname),
            Skills = BuildSkills(pmc),
            ScavSkills = BuildScavSkills(profile.CharacterData?.ScavData, pmc),
            HideoutAreas = BuildHideoutAreas(pmc),
            Quests = BuildQuests(pmc),
            Traders = BuildTraders(pmc),
        };
    }

    public List<ProfileEditMessage> Validate(ProfileEditModel edited)
    {
        List<ProfileEditMessage> errors = [];

        if (!MongoId.IsValidMongoId(edited.Id) || !saveServer.ProfileExists(new MongoId(edited.Id)))
        {
            errors.Add(new ProfileEditMessage("profiles-selected-profile-missing"));
            return errors;
        }

        var profileId = new MongoId(edited.Id);
        var username = edited.Username.Trim();

        if (string.IsNullOrWhiteSpace(username))
        {
            errors.Add(new ProfileEditMessage("profiles-username-required"));
        }
        else if (
            saveServer
                .GetProfiles()
                .Any(profile =>
                    profile.Key != profileId
                    && string.Equals(profile.Value.ProfileInfo?.Username, username, StringComparison.OrdinalIgnoreCase)
                )
        )
        {
            errors.Add(new ProfileEditMessage("profiles-username-exists"));
        }

        if (edited.HasCharacter)
        {
            var nickname = edited.PmcNickname.Trim();

            if (string.IsNullOrWhiteSpace(nickname) || nickname.Length > MaxNicknameLength)
            {
                errors.Add(new ProfileEditMessage("profiles-nickname-length", MaxNicknameLength));
            }
            else if (profileHelper.IsNicknameTaken(new ValidateNicknameRequestData { Nickname = nickname }, profileId))
            {
                errors.Add(new ProfileEditMessage("profiles-nickname-taken"));
            }
        }

        if (edited.PmcExperience is null or < 0)
        {
            errors.Add(new ProfileEditMessage("profiles-experience-not-negative"));
        }

        if (
            edited
                .Skills.Concat(edited.ScavSkills)
                .Any(skill => skill.Level is < 0 or > MaxSkillLevel || skill.ProgressInLevel is < 0 or >= 100)
        )
        {
            errors.Add(new ProfileEditMessage("profiles-skill-range"));
        }

        if (edited.HideoutAreas.Any(area => area.Level < 0 || area.Level > area.MaxLevel))
        {
            errors.Add(new ProfileEditMessage("profiles-hideout-level-range"));
        }

        if (edited.Quests.GroupBy(quest => quest.Id).Any(group => group.Count() > 1))
        {
            errors.Add(new ProfileEditMessage("profiles-quest-queued-once"));
        }

        if (edited.Traders.Any(trader => trader.LoyaltyLevel < 1 || trader.LoyaltyLevel > trader.MaxLoyaltyLevel))
        {
            errors.Add(new ProfileEditMessage("profiles-trader-loyalty-range"));
        }

        if (edited.Traders.Any(trader => trader.SalesSum < 0 || trader.NextResupply < 0))
        {
            errors.Add(new ProfileEditMessage("profiles-trader-values-not-negative"));
        }

        return errors;
    }

    /// <summary>
    ///     Apply the fields that differ between the model the editor was opened with and the edited one, then save.
    ///     Untouched fields keep whatever the game wrote since the editor opened
    /// </summary>
    /// <param name="original">Model the editor was opened with</param>
    /// <param name="edited">Model as the admin left it</param>
    /// <returns>Notes about changes the server adjusted</returns>
    public async Task<List<ProfileEditMessage>> SaveEditsAsync(ProfileEditModel original, ProfileEditModel edited)
    {
        var profileId = new MongoId(edited.Id);

        if (saveServer.IsProfileInvalidOrUnloadable(profileId))
        {
            throw new InvalidOperationException("The server had trouble loading this profile, so it won't save changes to it.");
        }

        var profile = saveServer.GetProfile(profileId);
        var pmc = profile.CharacterData?.PmcData;
        List<ProfileEditMessage> notes = [];

        if (edited.Username.Trim() != original.Username && profile.ProfileInfo is not null)
        {
            profile.ProfileInfo.Username = edited.Username.Trim();
        }

        if (pmc?.Info is not null)
        {
            if (edited.PmcNickname.Trim() != original.PmcNickname)
            {
                pmc.Info.Nickname = edited.PmcNickname.Trim();
                pmc.Info.LowerNickname = pmc.Info.Nickname.ToLowerInvariant();
            }

            if (edited.PmcExperience != original.PmcExperience)
            {
                pmc.Info.Experience = edited.PmcExperience;
                pmc.Info.Level = profileHelper.GetLevelFromExperience(edited.PmcExperience ?? 0);
            }

            ApplySkills(pmc, original.Skills, edited.Skills);
            ApplyHideout(pmc, profileId, original, edited, notes);
            ApplyQuests(pmc, profileId, original, edited);
            ApplyTraders(pmc, original, edited, notes);
        }

        var scav = profile.CharacterData?.ScavData;
        if (scav is not null)
        {
            ApplySkills(scav, original.ScavSkills, edited.ScavSkills);
        }

        await saveServer.SaveProfileAsync(profileId);

        if (pmc is not null && IsOnline(profileId))
        {
            notes.AddRange(await PushToGameAsync(profileId, pmc, original, edited));
        }

        return notes;
    }

    // A running client keeps the values it loaded until it gets these events, and it only applies them outside a raid
    private async Task<List<ProfileEditMessage>> PushToGameAsync(
        MongoId profileId,
        PmcData pmc,
        ProfileEditModel original,
        ProfileEditModel edited
    )
    {
        if (IsInRaid(profileId))
        {
            return [new ProfileEditMessage("profiles-live-in-raid")];
        }

        List<WsProfileChangeEvent> events = [];

        void Add(NotificationEventType type, Dictionary<string, double?> changes)
        {
            if (changes.Count > 0)
            {
                events.Add(
                    new WsProfileChangeEvent
                    {
                        EventType = type,
                        EventIdentifier = new MongoId(),
                        Changes = changes,
                    }
                );
            }
        }

        if (edited.PmcExperience != original.PmcExperience)
        {
            Add(NotificationEventType.ProfileLevel, new Dictionary<string, double?> { { pmc.Id!.Value.ToString(), pmc.Info?.Experience } });
        }

        var originalSkills = original.Skills.ToDictionary(skill => skill.Id);
        Add(
            NotificationEventType.SkillPoints,
            edited
                .Skills.Where(skill => originalSkills.GetValueOrDefault(skill.Id)?.TotalProgress != skill.TotalProgress)
                .ToDictionary(skill => skill.Id, skill => (double?)skill.TotalProgress)
        );

        // Raising loyalty also raises standing and sales on save, so the values sent are the saved ones
        var originalTraders = original.Traders.ToDictionary(trader => trader.Id);
        var changedTraders = edited
            .Traders.Where(trader =>
            {
                var before = originalTraders.GetValueOrDefault(trader.Id);
                return before is null
                    || before.LoyaltyLevel != trader.LoyaltyLevel
                    || before.Standing != trader.Standing
                    || before.SalesSum != trader.SalesSum
                    || before.Unlocked != trader.Unlocked;
            })
            .Select(trader => trader.Id)
            .Where(id => pmc.TradersInfo?.ContainsKey(id) == true)
            .ToList();

        Add(NotificationEventType.TraderStanding, changedTraders.ToDictionary(id => id, id => pmc.TradersInfo![id].Standing));
        Add(NotificationEventType.TraderSalesSum, changedTraders.ToDictionary(id => id, id => (double?)pmc.TradersInfo![id].SalesSum));
        Add(
            NotificationEventType.UnlockTrader,
            changedTraders
                .Where(id => originalTraders.GetValueOrDefault(id)?.Unlocked != pmc.TradersInfo![id].Unlocked)
                .ToDictionary(id => id, id => (double?)(pmc.TradersInfo![id].Unlocked == true ? 1 : 0))
        );

        // The client reloads the profile for a hideout change, which also picks up anything else saved here
        var originalAreas = original.HideoutAreas.ToDictionary(area => area.Type);
        Add(
            NotificationEventType.HideoutAreaLevel,
            edited
                .HideoutAreas.Where(area => originalAreas.GetValueOrDefault(area.Type)?.Level != area.Level)
                .ToDictionary(area => area.Type, area => (double?)area.Level)
        );

        foreach (var changeEvent in events)
        {
            await notificationSendHelper.SendMessageAsync(profileId, changeEvent);
        }

        var needsRelog =
            QuestsChanged(original, edited).Any()
            || edited.PmcNickname.Trim() != original.PmcNickname
            || edited.Username.Trim() != original.Username;

        List<ProfileEditMessage> notes = [];
        if (events.Count > 0)
        {
            notes.Add(new ProfileEditMessage("profiles-live-sent"));
        }

        if (needsRelog && !events.Any(changeEvent => changeEvent.EventType == NotificationEventType.HideoutAreaLevel))
        {
            notes.Add(new ProfileEditMessage("profiles-live-relog"));
        }

        return notes;
    }

    /// <summary>
    ///     Raise a profile's prestige
    /// </summary>
    /// <param name="profileId">Profile to raise</param>
    /// <param name="targetLevel">Prestige level to end up at</param>
    /// <param name="fullWipe">True to wipe the profile and grant the prestige when its character is created again</param>
    public async Task GrantPrestigeAsync(MongoId profileId, int targetLevel, bool fullWipe)
    {
        var profile = saveServer.GetProfile(profileId);
        var pmc = profile.CharacterData?.PmcData ?? throw new InvalidOperationException("This profile has no character yet.");
        var tiers = templateTable.Prestige?.Elements ?? [];
        var currentLevel = pmc.Info?.GetPrestigeLevel(PrestigeGameModes.Pve) ?? 0;

        if (targetLevel <= currentLevel || targetLevel > tiers.Count)
        {
            throw new InvalidOperationException($"Choose a prestige above {currentLevel} and up to {tiers.Count}.");
        }

        profile.SptData ??= profileHelper.GetDefaultSptDataObject();

        if (fullWipe)
        {
            profile.SptData.PendingPrestige = new PendingPrestige { PrestigeLevel = targetLevel };
            profile.ProfileInfo!.IsWiped = true;
        }
        else
        {
            pmc.Prestige ??= [];
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            // Lower tiers are flagged too because an earlier skip may have left them out
            for (var index = 0; index < targetLevel; index++)
            {
                var tier = tiers[index];
                pmc.Prestige.TryAdd(tier.Id, now);

                if (
                    index < PrestigeHelper.PrestigeLevelAchievements.Count
                    && pmc.Achievements?.ContainsKey(PrestigeHelper.PrestigeLevelAchievements[index]) != true
                )
                {
                    rewardHelper.AddAchievementToProfile(profile, PrestigeHelper.PrestigeLevelAchievements[index]);
                }

                if (index >= currentLevel)
                {
                    prestigeHelper.AddPrestigeRewardsToProfile(profileId, profile, tier.Rewards ?? []);
                }
            }

            // As with a wipe, only the level just reached pays out TarCoins
            foreach (var reward in tiers[targetLevel - 1].Rewards ?? [])
            {
                if (reward.Type == RewardType.Tarcoin)
                {
                    pmc.TarCoinBalance = (pmc.TarCoinBalance ?? 0) + Convert.ToInt32(reward.Value ?? 0);
                }
            }

            pmc.Info!.SetPrestigeLevel(PrestigeGameModes.Pve, targetLevel);
        }

        await saveServer.SaveProfileAsync(profileId);
    }

    private static void ApplySkills(PmcData character, List<ProfileSkillEditModel> original, List<ProfileSkillEditModel> edited)
    {
        var skills = character.Skills?.Common?.ToList() ?? [];
        var originalSkills = original.ToDictionary(skill => skill.Id);
        var added = false;

        foreach (var skillEdit in edited)
        {
            if (originalSkills.TryGetValue(skillEdit.Id, out var originalSkill) && originalSkill.TotalProgress == skillEdit.TotalProgress)
            {
                continue;
            }

            var skill = skills.FirstOrDefault(skill => skill.Id.ToString() == skillEdit.Id);
            if (skill is not null)
            {
                skill.Progress = skillEdit.TotalProgress;
            }
            else if (skillEdit.TotalProgress > 0 && Enum.TryParse<SkillTypes>(skillEdit.Id, out var skillType))
            {
                skills.Add(new CommonSkill { Id = skillType, Progress = skillEdit.TotalProgress });
                added = true;
            }
        }

        // A scav that has never raided has no skill list yet, so edited skills are created
        if (added)
        {
            character.Skills ??= new Skills { Mastering = [], Points = 0 };
            character.Skills.Common = skills;
        }
    }

    // Each raised level runs the game's own upgrade completion, which also adds the bonuses, stash size and containers
    private void ApplyHideout(
        PmcData pmc,
        MongoId profileId,
        ProfileEditModel original,
        ProfileEditModel edited,
        List<ProfileEditMessage> notes
    )
    {
        var areas = pmc.Hideout?.Areas;
        if (areas is null)
        {
            return;
        }

        var originalAreas = original.HideoutAreas.ToDictionary(area => area.Type);
        var output = eventOutputHolder.GetOutput(profileId);

        foreach (var areaEdit in edited.HideoutAreas)
        {
            if (
                !Enum.TryParse<HideoutAreas>(areaEdit.Type, out var areaType)
                || !originalAreas.TryGetValue(areaEdit.Type, out var originalArea)
            )
            {
                continue;
            }

            var area = areas.FirstOrDefault(area => area.Type == areaType);
            if (area is null)
            {
                continue;
            }

            if (areaEdit.CompleteConstruction && area.Constructing == true)
            {
                CompleteUpgrade(pmc, profileId, areaType, output);
            }
            else if (originalArea.Constructing && !areaEdit.Constructing)
            {
                area.Constructing = false;
                area.CompleteTime = 0;
            }

            if (areaEdit.Level != originalArea.Level)
            {
                if (areaEdit.Level > (area.Level ?? 0))
                {
                    while ((area.Level ?? 0) < areaEdit.Level && CompleteUpgrade(pmc, profileId, areaType, output)) { }
                }
                else
                {
                    area.Level = areaEdit.Level;
                    notes.Add(new ProfileEditMessage("profiles-hideout-lowered", areaEdit.Label));
                }
            }

            if (areaEdit.Active != originalArea.Active)
            {
                area.Active = areaEdit.Active;
            }

            if (areaEdit.PassiveBonusesEnabled != originalArea.PassiveBonusesEnabled)
            {
                area.PassiveBonusesEnabled = areaEdit.PassiveBonusesEnabled;
            }
        }
    }

    private bool CompleteUpgrade(
        PmcData pmc,
        MongoId profileId,
        HideoutAreas areaType,
        SPTarkov.Server.Core.Models.Eft.ItemEvent.ItemEventRouterResponse output
    )
    {
        var area = pmc.Hideout!.Areas!.First(area => area.Type == areaType);
        var levelBefore = area.Level ?? 0;

        hideoutController.UpgradeComplete(pmc, new HideoutUpgradeCompleteRequestData { AreaType = areaType }, profileId, output);

        return (area.Level ?? 0) > levelBefore;
    }

    private static IEnumerable<QuestChange> QuestsChanged(ProfileEditModel original, ProfileEditModel edited)
    {
        var before = original.Quests.ToDictionary(quest => quest.Id);
        return edited
            .Quests.Where(quest => before.ContainsKey(quest.Id))
            .Select(quest => new QuestChange(before[quest.Id], quest))
            .Where(change =>
                change.Before.Status != change.After.Status
                || change.Before.Removed != change.After.Removed
                || !change.Before.Done.SetEquals(change.After.Done)
                || change.Before.Progress.Count != change.After.Progress.Count
                || change.Before.Progress.Any(entry => change.After.Progress.GetValueOrDefault(entry.Key) != entry.Value)
            );
    }

    private sealed record QuestChange(ProfileQuestEditModel Before, ProfileQuestEditModel After);

    private void ApplyQuests(PmcData pmc, MongoId profileId, ProfileEditModel original, ProfileEditModel edited)
    {
        pmc.Quests ??= [];
        pmc.TaskConditionCounters ??= [];
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var unearned = questVariableHelper.GetUnearnedMembers(pmc);

        // Completions run last so the game's completion sees every other status the admin set, prerequisites included
        var changes = QuestsChanged(original, edited).OrderBy(change => change.After.Status == QuestStatusEnum.Success).ToList();
        foreach (var change in changes)
        {
            var before = change.Before;
            var after = change.After;
            if (!MongoId.IsValidMongoId(after.Id))
            {
                continue;
            }

            var questId = new MongoId(after.Id);
            if (after.Removed)
            {
                pmc.Quests.RemoveAll(quest => quest.QId == questId);
                RemoveConditionCounters(pmc, questId);
                continue;
            }

            var quest = pmc.Quests.FirstOrDefault(quest => quest.QId == questId);
            if (quest is null)
            {
                if (after.Status == QuestStatusEnum.Locked && after.Progress.Count == 0 && after.Done.Count == 0)
                {
                    continue;
                }

                quest = new QuestStatus
                {
                    QId = questId,
                    StartTime = now,
                    Status = QuestStatusEnum.Locked,
                    StatusTimers = [],
                    CompletedConditions = [],
                };
                pmc.Quests.Add(quest);
            }

            quest.StatusTimers ??= [];
            quest.CompletedConditions ??= [];
            quest.AvailableAfter = null;

            if (before.Status != after.Status)
            {
                if (after.Status == QuestStatusEnum.Started)
                {
                    // The old counters would carry over into the restarted quest
                    questHelper.ResetQuestState(pmc, QuestStatusEnum.Started, questId);
                    RemoveConditionCounters(pmc, questId);
                }
                else if (after.Status == QuestStatusEnum.Success && edited.SendQuestRewards)
                {
                    WriteProgress(pmc, quest, after);
                    questHelper.CompleteQuest(
                        pmc,
                        new CompleteQuestRequestData
                        {
                            QuestId = questId,
                            RemoveExcessItems = false,
                            Action = "QuestComplete",
                        },
                        profileId
                    );
                    eventOutputHolder.ResetOutput(profileId);
                    continue;
                }
                else
                {
                    quest.Status = after.Status;
                    quest.StatusTimers[after.Status] = now;
                }
            }

            WriteProgress(pmc, quest, after);
        }

        if (changes.Count == 0)
        {
            return;
        }

        // Later quests unlock on these flags. Flags without a quest from before this edit came with the edition
        foreach (var flag in questVariableHelper.GetUnearnedMembers(pmc))
        {
            if (!unearned.Contains(flag))
            {
                pmc.Variables!.Remove(flag);
            }
        }

        questVariableHelper.SyncAll(pmc);
    }

    private void WriteProgress(PmcData pmc, QuestStatus quest, ProfileQuestEditModel edit)
    {
        var info = questCatalogService.Quests.GetValueOrDefault(edit.Id);
        if (info is null)
        {
            return;
        }

        foreach (var objective in info.Objectives)
        {
            var conditionId = new MongoId(objective.Id);
            if (edit.Progress.TryGetValue(objective.Id, out var value))
            {
                pmc.TaskConditionCounters![conditionId] = new TaskConditionCounter
                {
                    Id = conditionId,
                    SourceId = quest.QId,
                    Type = objective.Type,
                    Value = value,
                };
            }

            quest.CompletedConditions!.Remove(objective.Id);
            if (edit.Done.Contains(objective.Id))
            {
                quest.CompletedConditions.Add(objective.Id);
            }
        }
    }

    private static void RemoveConditionCounters(PmcData pmc, MongoId questId)
    {
        var counters = pmc.TaskConditionCounters;
        if (counters is null)
        {
            return;
        }

        foreach (var counterId in counters.Where(counter => counter.Value.SourceId == questId).Select(counter => counter.Key).ToList())
        {
            counters.Remove(counterId);
        }
    }

    // Every trade recalculates loyalty from standing, sales and player level, so a raised loyalty needs that level's minimums too
    private void ApplyTraders(PmcData pmc, ProfileEditModel original, ProfileEditModel edited, List<ProfileEditMessage> notes)
    {
        var tradersInfo = pmc.TradersInfo;
        if (tradersInfo is null)
        {
            return;
        }

        var originalTraders = original.Traders.ToDictionary(trader => trader.Id);

        foreach (var traderEdit in edited.Traders)
        {
            if (!originalTraders.TryGetValue(traderEdit.Id, out var originalTrader) || !MongoId.IsValidMongoId(traderEdit.Id))
            {
                continue;
            }

            var traderId = new MongoId(traderEdit.Id);
            if (!tradersInfo.TryGetValue(traderId, out var traderInfo))
            {
                continue;
            }

            if (traderEdit.Unlocked != originalTrader.Unlocked)
            {
                traderInfo.Unlocked = traderEdit.Unlocked;
            }

            if (traderEdit.NextResupply != originalTrader.NextResupply)
            {
                traderInfo.NextResupply = (long)Math.Round(traderEdit.NextResupply);
            }

            var standingChanged = traderEdit.Standing != originalTrader.Standing;
            var salesChanged = traderEdit.SalesSum != originalTrader.SalesSum;

            if (standingChanged)
            {
                traderInfo.Standing = Math.Round(traderEdit.Standing, 2);
            }

            if (salesChanged)
            {
                traderInfo.SalesSum = (long)Math.Round(traderEdit.SalesSum);
            }

            if (traderEdit.LoyaltyLevel == originalTrader.LoyaltyLevel)
            {
                if (standingChanged || salesChanged)
                {
                    traderHelper.LevelUp(traderId, pmc);
                }

                continue;
            }

            if (traderEdit.LoyaltyLevel < originalTrader.LoyaltyLevel)
            {
                traderInfo.LoyaltyLevel = traderEdit.LoyaltyLevel;
                notes.Add(new ProfileEditMessage("profiles-trader-loyalty-lowered", traderEdit.Label));
                continue;
            }

            var loyaltyLevel = tradersTable.GetTrader(traderId)?.Base?.LoyaltyLevels?.ElementAtOrDefault(traderEdit.LoyaltyLevel - 1);
            if (loyaltyLevel is not null)
            {
                traderInfo.Standing = Math.Max(traderInfo.Standing ?? 0d, loyaltyLevel.MinStanding);
                traderInfo.SalesSum = Math.Max(traderInfo.SalesSum ?? 0L, loyaltyLevel.MinSalesSum);
            }

            traderHelper.LevelUp(traderId, pmc);

            if (traderInfo.LoyaltyLevel != traderEdit.LoyaltyLevel)
            {
                notes.Add(new ProfileEditMessage("profiles-trader-loyalty-player-level", traderEdit.Label, traderInfo.LoyaltyLevel ?? 1));
            }
        }
    }

    private static List<ProfileSkillEditModel> BuildSkills(PmcData? pmc)
    {
        return pmc?.Skills?.Common?.Select(skill => BuildSkill(skill.Id, skill.Progress)).OrderBy(skill => skill.Label).ToList() ?? [];
    }

    // The PMC's skills are listed too, so a scav without saved skills can still be edited
    private static List<ProfileSkillEditModel> BuildScavSkills(PmcData? scav, PmcData? pmc)
    {
        var progress = scav?.Skills?.Common?.ToDictionary(skill => skill.Id, skill => skill.Progress) ?? [];
        var skillIds = (pmc?.Skills?.Common?.Select(skill => skill.Id) ?? []).Union(progress.Keys);

        return skillIds.Select(id => BuildSkill(id, progress.GetValueOrDefault(id))).OrderBy(skill => skill.Label).ToList();
    }

    private static ProfileSkillEditModel BuildSkill(SkillTypes id, double progress)
    {
        var level = ProfileLabels.SkillLevel(progress);
        return new ProfileSkillEditModel
        {
            Id = id.ToString(),
            Label = ProfileLabels.Skill(id.ToString()),
            Level = level,
            ProgressInLevel = level >= MaxSkillLevel ? 0d : Math.Round(Math.Clamp(progress - (level * 100d), 0d, 99.99d), 2),
        };
    }

    private List<ProfileHideoutAreaEditModel> BuildHideoutAreas(PmcData? pmc)
    {
        return pmc?.Hideout?.Areas?.Select(area => new ProfileHideoutAreaEditModel
                {
                    Type = area.Type.ToString(),
                    Label = ConfigJsonLabels.Humanize(area.Type.ToString()),
                    Level = Math.Max(0, area.Level ?? 0),
                    MaxLevel = GetHideoutAreaMaxLevel(area.Type, area.Level ?? 0),
                    Active = area.Active == true,
                    PassiveBonusesEnabled = area.PassiveBonusesEnabled == true,
                    Constructing = area.Constructing == true,
                    CompleteTime = area.CompleteTime,
                })
                .OrderBy(area => area.Label)
                .ToList()
            ?? [];
    }

    private int GetHideoutAreaMaxLevel(HideoutAreas areaType, int currentLevel)
    {
        var stages = hideoutTable.Areas.Concat(hideoutTable.CustomAreas ?? []).FirstOrDefault(area => area.Type == areaType)?.Stages;
        var maxStage = stages?.Keys.Select(stage => int.TryParse(stage, out var level) ? level : 0).DefaultIfEmpty(0).Max() ?? 0;

        return Math.Max(currentLevel, maxStage);
    }

    private List<ProfileQuestEditModel> BuildQuests(PmcData? pmc)
    {
        if (pmc is null)
        {
            return [];
        }

        var inProfile = (pmc.Quests ?? []).DistinctBy(quest => quest.QId).ToDictionary(quest => quest.QId.ToString());
        var counters = (pmc.TaskConditionCounters ?? [])
            .Values.Where(counter => counter.Id is not null)
            .ToDictionary(counter => counter.Id!.Value.ToString());
        var reachable = questReachService.GetReachableQuests(pmc);

        return questCatalogService
            .Quests.Values.Where(quest => reachable.Contains(new MongoId(quest.Id)))
            .Select(quest =>
            {
                var status = inProfile.GetValueOrDefault(quest.Id);
                return new ProfileQuestEditModel
                {
                    Id = quest.Id,
                    Label = quest.Name,
                    Status = status?.Status ?? QuestStatusEnum.Locked,
                    InProfile = status is not null,
                    Progress = quest
                        .Objectives.Where(objective => counters.ContainsKey(objective.Id))
                        .ToDictionary(objective => objective.Id, objective => (int)(counters[objective.Id].Value ?? 0)),
                    Done = [.. (status?.CompletedConditions ?? []).Intersect(quest.Objectives.Select(objective => objective.Id))],
                };
            })
            .OrderBy(quest => quest.Label)
            .ToList();
    }

    private List<ProfileTraderEditModel> BuildTraders(PmcData? pmc)
    {
        var locale = localeService.GetLocaleDb();

        return pmc?.TradersInfo?.Where(trader => !StoryTraders.Contains(trader.Key))
                .Select(trader =>
                {
                    var traderBase = tradersTable.GetTrader(trader.Key)?.Base;
                    var maxLoyalty = Math.Max(1, traderBase?.LoyaltyLevels?.Count ?? 1);

                    return new ProfileTraderEditModel
                    {
                        Id = trader.Key.ToString(),
                        Label = locale.GetValueOrDefault($"{trader.Key} Nickname") ?? traderBase?.Nickname ?? trader.Key.ToString(),
                        Avatar = traderBase?.Avatar ?? string.Empty,
                        LoyaltyLevel = Math.Clamp(trader.Value.LoyaltyLevel ?? 1, 1, maxLoyalty),
                        MaxLoyaltyLevel = maxLoyalty,
                        Standing = Math.Round(trader.Value.Standing ?? 0d, 2),
                        SalesSum = Math.Max(0d, trader.Value.SalesSum ?? 0d),
                        NextResupply = Math.Max(0d, trader.Value.NextResupply ?? 0d),
                        Unlocked = trader.Value.Unlocked == true,
                    };
                })
                .OrderBy(trader => trader.Label)
                .ToList()
            ?? [];
    }
}
