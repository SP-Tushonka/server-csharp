using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Models.Eft.Quests;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Routers;
using SPTarkov.Server.Core.Services;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Cloners;

namespace SPTarkov.Server.Core.Controllers;

[Injectable]
public class QuestController(
    ISptLogger<QuestController> logger,
    TimeUtil timeUtil,
    HttpResponseUtil httpResponseUtil,
    EventOutputHolder eventOutputHolder,
    MailSendService mailSendService,
    QuestHelper questHelper,
    QuestMessageHelper questMessageHelper,
    QuestAvailabilityHelper questAvailabilityHelper,
    StoryProgressHelper storyProgressHelper,
    ProfileHelper profileHelper,
    QuestRewardHelper questRewardHelper,
    ServerLocalisationService serverLocalisationService,
    ICloner cloner
)
{
    /// <summary>
    ///     Handle client/quest/list
    ///     Get all quests visible to player
    ///     Exclude quests with incomplete preconditions (level/loyalty)
    /// </summary>
    /// <param name="sessionId">Session/Player id</param>
    /// <returns>Collection of Quest</returns>
    public List<Quest> GetClientQuests(MongoId sessionId)
    {
        return questHelper.GetClientQuests(sessionId);
    }

    /// <summary>
    ///     Handle AddQuestNote event
    ///     Add a quest note to the profile as unread
    /// </summary>
    /// <param name="pmcData">Player profile</param>
    /// <param name="request">Add quest note request</param>
    /// <param name="sessionID">Session id</param>
    /// <returns>ItemEventRouterResponse</returns>
    public ItemEventRouterResponse AddQuestNote(PmcData pmcData, AddQuestNoteRequest request, MongoId sessionID)
    {
        var output = eventOutputHolder.GetOutput(sessionID);
        pmcData.QuestNotes ??= [];
        pmcData.QuestNotes.TryAdd(request.NoteId, false);

        // The journal only shows the note once the response names it
        if (output.ProfileChanges.TryGetValue(sessionID, out var profileChanges))
        {
            profileChanges.NewQuestNotes ??= [];
            profileChanges.NewQuestNotes.Add(request.NoteId);
        }

        return output;
    }

    /// <summary>
    ///     Handle ReadQuestNote event
    ///     Flag a quest note as read
    /// </summary>
    /// <param name="pmcData">Player profile</param>
    /// <param name="request">Read quest note request</param>
    /// <param name="sessionID">Session id</param>
    /// <returns>ItemEventRouterResponse</returns>
    public ItemEventRouterResponse ReadQuestNote(PmcData pmcData, ReadQuestNoteRequest request, MongoId sessionID)
    {
        var output = eventOutputHolder.GetOutput(sessionID);
        pmcData.QuestNotes ??= [];
        pmcData.QuestNotes[request.NoteId] = true;

        return output;
    }

    /// <summary>
    ///     Handle CompleteItem event
    ///     Flag a note or tape read outside of a raid as completed and start the quests it begins, the item itself is kept
    /// </summary>
    /// <param name="pmcData">Player profile</param>
    /// <param name="request">Complete item request</param>
    /// <param name="sessionID">Session id</param>
    /// <returns>ItemEventRouterResponse</returns>
    public ItemEventRouterResponse CompleteItem(PmcData pmcData, CompleteItemRequest request, MongoId sessionID)
    {
        var output = eventOutputHolder.GetOutput(sessionID);

        pmcData.CompletableItems ??= [];
        pmcData.CompletableItems[request.CompletableItemId] = true;

        if (!output.ProfileChanges.TryGetValue(sessionID, out var profileChanges))
        {
            return output;
        }

        var startedBefore = GetStartedQuestIds(pmcData);
        List<Quest> started = [];
        foreach (var quest in questHelper.GetClientQuests(sessionID))
        {
            if (quest.SptStatus == QuestStatusEnum.Started && !startedBefore.Contains(quest.Id))
            {
                started.Add(quest);
            }
        }

        profileChanges.Quests ??= [];
        profileChanges.Quests.AddRange(MarkAutoStarted(started));

        return output;
    }

    public ItemEventRouterResponse ReadQuestData(PmcData pmcData, ReadQuestDataRequest request, MongoId sessionID)
    {
        var output = eventOutputHolder.GetOutput(sessionID);
        pmcData.ReadQuestData ??= [];
        if (!pmcData.ReadQuestData.Contains(request.QuestId))
        {
            pmcData.ReadQuestData.Add(request.QuestId);
        }

        return output;
    }

    /// <summary>
    ///     Handle QuestAccept event
    ///     Handle the client accepting a quest and starting it
    ///     Send starting rewards if any to player and
    ///     Send start notification if any to player
    /// </summary>
    /// <param name="pmcData">Players PMC profile</param>
    /// <param name="acceptedQuest">Quest accepted</param>
    /// <param name="sessionID">Session/Player id</param>
    /// <returns>ItemEventRouterResponse</returns>
    public ItemEventRouterResponse AcceptQuest(PmcData pmcData, AcceptQuestRequestData acceptedQuest, MongoId sessionID)
    {
        var acceptQuestResponse = eventOutputHolder.GetOutput(sessionID);

        // Does quest exist in profile
        // Restarting a failed quest can mean quest exists in profile
        var existingQuestStatus = pmcData.Quests.FirstOrDefault(x => x.QId == acceptedQuest.QuestId);
        if (existingQuestStatus is not null)
        {
            // Update existing
            questHelper.ResetQuestState(pmcData, QuestStatusEnum.Started, acceptedQuest.QuestId);

            // Need to send client an empty list of completedConditions (Unsure if this does anything)
            acceptQuestResponse.ProfileChanges[sessionID].QuestsStatus.Add(existingQuestStatus);
        }
        else
        {
            // Add new quest to server profile
            var newQuest = questHelper.GetQuestReadyForProfile(pmcData, QuestStatusEnum.Started, acceptedQuest);
            pmcData.Quests.Add(newQuest);
        }

        // Create a dialog message for starting the quest.
        // Note that for starting quests, the correct locale field is "description", not "startedMessageText".
        var questFromDb = questHelper.GetQuestFromDb(acceptedQuest.QuestId, pmcData);

        if (questFromDb.Conditions?.AvailableForFinish is not null)
        {
            AddTaskConditionCountersToProfile(questFromDb.Conditions.AvailableForFinish, pmcData, acceptedQuest.QuestId);
        }

        // Get messageId of text to send to player as text message in game
        var messageId = questMessageHelper.GetMessageIdForQuestStart(questFromDb);

        // Apply non-item rewards to profile + return item rewards
        var startedQuestRewardItems = questRewardHelper.ApplyQuestReward(
            pmcData,
            acceptedQuest.QuestId,
            QuestStatusEnum.Started,
            sessionID,
            acceptQuestResponse
        );

        // Send started text + any starting reward items found above to player
        var startedRewards = startedQuestRewardItems.ToList();
        if (questMessageHelper.QuestMessageIsWorthSending(questFromDb, messageId, startedRewards))
        {
            mailSendService.SendLocalisedNpcMessageToPlayer(
                sessionID,
                questFromDb.TraderId,
                MessageType.QuestStart,
                messageId,
                startedRewards,
                timeUtil.GetHoursAsSeconds((int)questMessageHelper.GetMailItemRedeemTimeHoursForProfile(pmcData))
            );
        }

        // Having accepted new quest, look for newly unlocked quests and inform client of them
        var newlyAccessibleQuests = questHelper.GetNewlyAccessibleQuestsWhenStartingQuest(acceptedQuest.QuestId, sessionID);
        if (newlyAccessibleQuests.Count > 0)
        {
            acceptQuestResponse.ProfileChanges[sessionID].Quests.AddRange(newlyAccessibleQuests);
        }

        acceptQuestResponse.ProfileChanges[sessionID].Quests.AddRange(storyProgressHelper.StartQuestsStartedWith(pmcData, acceptedQuest.QuestId));

        return acceptQuestResponse;
    }

    /// <summary>
    ///     Add a quest condition counters to chosen profile
    ///     Currently only used to add `SellItemToTrader` conditions
    /// </summary>
    /// <param name="questConditionsToAdd">Conditions to iterate over and possibly add to profile</param>
    /// <param name="pmcData">Players PMC profile</param>
    /// <param name="questId">Quest where conditions originated</param>
    protected void AddTaskConditionCountersToProfile(IEnumerable<QuestCondition> questConditionsToAdd, PmcData pmcData, MongoId questId)
    {
        foreach (var condition in questConditionsToAdd.Where(condition => condition.ConditionType == "SellItemToTrader"))
        {
            if (pmcData.TaskConditionCounters.ContainsKey(condition.Id))
            {
                logger.Debug(
                    $"Condition counter: {condition.ConditionType} already exists for quest: {questId} in profile: {pmcData.SessionId}, skipping"
                );
                continue;
            }

            pmcData.TaskConditionCounters.Add(
                condition.Id,
                new TaskConditionCounter
                {
                    Id = condition.Id,
                    SourceId = questId,
                    Type = condition.ConditionType,
                    Value = 0,
                }
            );
        }
    }

    /// <summary>
    ///     Handle client/quest/complete
    /// </summary>
    /// <param name="sessionId">Session/Player id</param>
    /// <param name="request">Quest the client finished</param>
    /// <returns>Templates of the quests that start as a result</returns>
    public AutoStartQuestsResponse CompleteStoryQuest(MongoId sessionId, CompleteStoryQuestRequest request)
    {
        var pmcData = profileHelper.GetPmcProfile(sessionId);
        if (pmcData is null)
        {
            return new AutoStartQuestsResponse { Templates = [], DeletedQuestItems = [] };
        }

        var questInDb = questHelper.GetQuestFromDb(request.QuestId, pmcData);
        if (questInDb is null)
        {
            logger.Warning($"client/quest/complete named a quest that is not in the database: '{request.QuestId}'");

            return new AutoStartQuestsResponse { Templates = [], DeletedQuestItems = [] };
        }

        var before = questHelper.GetClientQuests(sessionId).Select(quest => quest.Id).ToHashSet();

        CompleteQuest(pmcData, new CompleteQuestRequestData { QuestId = request.QuestId }, sessionId);

        // Quests the server started off the back of that completion, so the raid's quest book learns about
        // them. Tasks that merely became available stay with their trader until the player accepts them.
        var started = questHelper
            .GetClientQuests(sessionId)
            .Where(quest =>
                !before.Contains(quest.Id) && quest.SptStatus == QuestStatusEnum.Started && !quest.AutoStartConditionsMet(pmcData)
            )
            .ToList();

        return new AutoStartQuestsResponse { Templates = MarkAutoStarted(started), DeletedQuestItems = [] };
    }

    protected static HashSet<MongoId> GetStartedQuestIds(PmcData pmcData)
    {
        HashSet<MongoId> started = [];
        foreach (var quest in pmcData.Quests ?? [])
        {
            if (quest.Status is not (QuestStatusEnum.Locked or QuestStatusEnum.AvailableForStart))
            {
                started.Add(quest.QId);
            }
        }

        return started;
    }

    // The client only creates a quest from an auto start template whose appear status is already Started
    protected static List<Quest> MarkAutoStarted(List<Quest> templates)
    {
        foreach (var template in templates)
        {
            template.Status = QuestStatusEnum.Started;
        }

        return templates;
    }

    /// <summary>
    ///     Handle client/completable-item/quests/list
    ///     The raid asks this after a note, tape or patch is read, then starts what comes back itself
    /// </summary>
    /// <param name="sessionId">Session/Player id</param>
    /// <param name="request">Template id of the item the player completed</param>
    /// <returns>Quests that item auto starts and the profile has not started yet</returns>
    public List<Quest> GetCompletableItemQuests(MongoId sessionId, CompletableItemQuestsRequest request)
    {
        var pmcData = profileHelper.GetPmcProfile(sessionId);
        if (pmcData is null)
        {
            return [];
        }

        var alreadyStarted = GetStartedQuestIds(pmcData);

        var quests = questHelper
            .GetQuestsFromDb()
            .Where(quest =>
                !alreadyStarted.Contains(quest.Id)
                && !questAvailabilityHelper.QuestIsForOtherSide(pmcData.Info?.Side, quest.Id)
                && (quest.Conditions?.AutoStart ?? []).Any(condition =>
                    condition.ConditionType == "CompletableItem" && condition.Target?.Item == request.CompletableItemId
                )
            );

        var templates = cloner.Clone(quests.ToList()) ?? [];
        foreach (var template in templates)
        {
            template.SptStatus = QuestStatusEnum.AvailableForStart;
        }

        return MarkAutoStarted(templates);
    }

    public ItemEventRouterResponse CompleteQuest(PmcData pmcData, CompleteQuestRequestData request, MongoId sessionId)
    {
        return questHelper.CompleteQuest(pmcData, request, sessionId);
    }

    /// <summary>
    ///     Handle /client/quest/fail. The client evaluates fail conditions itself and reports the quest
    ///     that failed, the answer carries what that opened up and the changed statuses.
    /// </summary>
    public FailStoryQuestResponse FailStoryQuest(MongoId sessionId, FailStoryQuestRequest request)
    {
        var pmcData = profileHelper.GetPmcProfile(sessionId);
        if (pmcData is null || questHelper.GetQuestFromDb(request.QuestId, pmcData) is null)
        {
            logger.Warning($"client/quest/fail named a quest that is not in the database: '{request.QuestId}'");

            return new FailStoryQuestResponse { Quests = [], QuestsStatus = [] };
        }

        var output = eventOutputHolder.GetOutput(sessionId);
        output.ProfileChanges[sessionId].Quests ??= [];
        var questsBefore = questHelper.GetClientQuests(sessionId);
        questHelper.FailQuest(
            pmcData,
            new FailQuestRequestData { QuestId = request.QuestId, RemoveExcessItems = false },
            sessionId,
            output
        );

        return new FailStoryQuestResponse
        {
            Quests = questHelper.GetOpenedQuests(questsBefore, sessionId),
            QuestsStatus = pmcData.Quests?.Where(quest => quest.QId == request.QuestId).ToList() ?? [],
        };
    }

    /// <summary>
    ///     Handle QuestHandover event
    ///     Player hands over an item to trader to complete/partially complete quest
    /// </summary>
    /// <param name="pmcData">Players PMC profile</param>
    /// <param name="request">Handover request</param>
    /// <param name="sessionID">Session/Player id</param>
    /// <returns>ItemEventRouterResponse</returns>
    public ItemEventRouterResponse HandoverQuest(PmcData pmcData, HandoverQuestRequestData request, MongoId sessionID)
    {
        var quest = questHelper.GetQuestFromDb(request.QuestId, pmcData);
        HashSet<string> handoverQuestTypes = ["HandoverItem", "WeaponAssembly"];
        var output = eventOutputHolder.GetOutput(sessionID);

        var isItemHandoverQuest = true;
        var handedInCount = 0;

        // Decrement number of items handed in
        QuestCondition? handoverRequirements = null;
        foreach (var condition in quest.Conditions.AvailableForFinish.Where(condition => condition.Id == request.ConditionId))
        {
            // Not a handover quest type, skip
            if (!handoverQuestTypes.Contains(condition.ConditionType))
            {
                continue;
            }

            handedInCount = int.Parse(condition.Value.ToString());
            isItemHandoverQuest = condition.ConditionType == handoverQuestTypes.FirstOrDefault(); // TODO: there's 2 values, why does it only check for the first
            handoverRequirements = condition;

            if (pmcData.TaskConditionCounters.TryGetValue(request.ConditionId, out var counter))
            {
                handedInCount -= (int)(counter.Value ?? 0);

                if (handedInCount <= 0)
                {
                    logger.Error(
                        serverLocalisationService.GetText(
                            "repeatable-quest_handover_failed_condition_already_satisfied",
                            new
                            {
                                questId = request.QuestId,
                                conditionId = request.ConditionId,
                                profileCounter = counter.Value,
                                value = handedInCount,
                            }
                        )
                    );

                    return output;
                }

                break;
            }
        }

        if (isItemHandoverQuest && handedInCount == 0)
        {
            return ShowRepeatableQuestInvalidConditionError(request.QuestId, request.ConditionId, output);
        }

        var totalItemCountToRemove = 0d;
        foreach (var itemHandover in request.Items)
        {
            var matchingItemInProfile = pmcData.Inventory.Items.FirstOrDefault(item => item.Id == itemHandover.Id);
            if (!(matchingItemInProfile is not null && handoverRequirements.Target.List.Contains(matchingItemInProfile.Template)))
            // Item handed in by player doesn't match what was requested
            {
                return ShowQuestItemHandoverMatchError(request, matchingItemInProfile, handoverRequirements, output);
            }

            // Remove the right quantity of given items
            var itemCountRequestedByClient = itemHandover.Count ?? 0;
            var itemStackSize = matchingItemInProfile.GetItemStackSize();

            var itemCountToRemove = Math.Min(Math.Min(itemCountRequestedByClient, itemStackSize), handedInCount - totalItemCountToRemove);

            totalItemCountToRemove += itemCountToRemove;

            if (itemCountToRemove < itemStackSize)
            {
                // Remove part of the stack, leaving the remainder in the inventory.
                var remainingStackSize = itemStackSize - (int)itemCountToRemove;

                questHelper.ChangeItemStack(pmcData, itemHandover.Id, remainingStackSize, sessionID, output);

                // Complete - handedInCount == totalItemCountToRemove
                if (Math.Abs(totalItemCountToRemove - handedInCount) < 0.01)
                {
                    break;
                }
            }
            else
            {
                // Remove item with children
                var toRemove = pmcData.Inventory.Items.GetItemWithChildrenTpls(itemHandover.Id).ToHashSet();
                var index = pmcData.Inventory.Items.Count;

                // Important: don't tell the client to remove the attachments, it will handle it
                output.ProfileChanges[sessionID].Items.DeletedItems.Add(new DeletedItem { Id = itemHandover.Id });

                // Important: loop backward when removing items from the array we're looping on
                while (index-- > 0)
                {
                    if (toRemove.Contains(pmcData.Inventory.Items[index].Id))
                    {
                        var removedItem = cloner.Clone(pmcData.Inventory.Items[index]);
                        pmcData.Inventory.Items.RemoveAt(index);

                        // The client hands in loose ammo from any stack of a magazine, not only the top one
                        if (removedItem.SlotId == "cartridges")
                        {
                            pmcData.Inventory.Items.RenumberCartridges(removedItem.ParentId!);
                        }
                    }
                }
            }
        }

        UpdateProfileTaskConditionCounterValue(pmcData, request.ConditionId, request.QuestId, (int)totalItemCountToRemove);

        return output;
    }

    /// <summary>
    ///     Show warning to user and write to log that repeatable quest failed a condition check
    /// </summary>
    /// <param name="questId">Quest id that failed</param>
    /// <param name="conditionId">Relevant condition id that failed</param>
    /// <param name="output">Client response</param>
    /// <returns>ItemEventRouterResponse</returns>
    protected ItemEventRouterResponse ShowRepeatableQuestInvalidConditionError(
        MongoId questId,
        MongoId conditionId,
        ItemEventRouterResponse output
    )
    {
        var errorMessage = serverLocalisationService.GetText(
            "repeatable-quest_handover_failed_condition_invalid",
            new { questId, conditionId }
        );
        logger.Error(errorMessage);

        return httpResponseUtil.AppendErrorToOutput(output, errorMessage, BackendErrorCodes.QuestBadParam);
    }

    /// <summary>
    ///     Show warning to user and write to log quest item handed over did not match what is required
    /// </summary>
    /// <param name="handoverQuestRequest">Handover request</param>
    /// <param name="itemHandedOver">Non-matching item found</param>
    /// <param name="handoverRequirements">Quest handover requirements</param>
    /// <param name="output">Response to send to user</param>
    /// <returns>ItemEventRouterResponse</returns>
    protected ItemEventRouterResponse ShowQuestItemHandoverMatchError(
        HandoverQuestRequestData handoverQuestRequest,
        Item? itemHandedOver,
        QuestCondition? handoverRequirements,
        ItemEventRouterResponse output
    )
    {
        var errorMessage = serverLocalisationService.GetText(
            "quest-handover_wrong_item",
            new
            {
                questId = handoverQuestRequest.QuestId,
                handedInTpl = itemHandedOver?.Template.ToString() ?? "UNKNOWN",
                requiredTpl = handoverRequirements.Target.List.FirstOrDefault(),
            }
        );
        logger.Error(errorMessage);

        return httpResponseUtil.AppendErrorToOutput(output, errorMessage);
    }

    /// <summary>
    ///     Increment a backend counter stored value by an amount
    ///     Create counter if it does not exist
    /// </summary>
    /// <param name="pmcData">Players PMC profile</param>
    /// <param name="conditionId">Backend counter id to update</param>
    /// <param name="questId">Quest id counter is associated with</param>
    /// <param name="counterValue">Value to increment the backend counter with</param>
    protected void UpdateProfileTaskConditionCounterValue(PmcData pmcData, MongoId conditionId, MongoId questId, int counterValue)
    {
        if (pmcData.TaskConditionCounters.GetValueOrDefault(conditionId) != null)
        {
            pmcData.TaskConditionCounters[conditionId].Value += counterValue;

            return;
        }

        pmcData.TaskConditionCounters.Add(
            conditionId,
            new TaskConditionCounter
            {
                Id = conditionId,
                SourceId = questId,
                Type = "HandoverItem",
                Value = counterValue,
            }
        );
    }

    /// <summary>
    ///     Handle /client/game/profile/items/moving - QuestFail
    /// </summary>
    /// <param name="pmcData">Players PMC profile</param>
    /// <param name="request">Fail quest request</param>
    /// <param name="sessionID">Session/Player id</param>
    /// <param name="output"></param>
    /// <returns>ItemEventRouterResponse</returns>
    public ItemEventRouterResponse FailQuest(
        PmcData pmcData,
        FailQuestRequestData request,
        MongoId sessionID,
        ItemEventRouterResponse output
    )
    {
        questHelper.FailQuest(pmcData, request, sessionID, output);

        return output;
    }
}
