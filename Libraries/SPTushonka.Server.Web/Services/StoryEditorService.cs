using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Quests;
using SPTarkov.Server.Core.Models.Eft.Ws;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Routers;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Web.Models.Profiles;
using SPTarkov.Server.Web.Utils;

namespace SPTarkov.Server.Web.Services;

/// <summary>
///     Shows a player's story and moves it forward through the game's own quest code, the way playing it would
/// </summary>
[Injectable(InjectionType.Singleton)]
public class StoryEditorService(
    SaveServer saveServer,
    ProfileHelper profileHelper,
    ProfileEditorService profileEditorService,
    QuestController questController,
    QuestHelper questHelper,
    QuestAvailabilityHelper questAvailabilityHelper,
    MainStoryChapterHelper mainStoryChapterHelper,
    NotificationSendHelper notificationSendHelper,
    MailSendService mailSendService,
    EventOutputHolder eventOutputHolder,
    QuestCatalogService questCatalogService,
    StoryUndoStore storyUndoStore,
    LocaleService localeService,
    TemplateTable templateTable,
    TimeUtil timeUtil,
    JsonUtil jsonUtil
)
{
    private const int SecondsPerDay = 86400;
    private const int MaxSteps = 400;
    private const int MaxWaits = 10;

    private readonly SemaphoreSlim _changes = new(1);
    private Dictionary<string, string>? _texts;

    private Dictionary<string, string> Texts
    {
        get
        {
            return _texts ??= QuestTexts.AddTo(
                localeService.GetLocaleDb(),
                templateTable.Quests.Values,
                localeService.GetDesiredGameLocale()
            );
        }
    }

    /// <summary>
    ///     Check whether the game hides the story from this player. It does for profiles from before 1.0
    /// </summary>
    /// <param name="profileId">Profile to check</param>
    /// <returns>True when the player gets no story until they wipe</returns>
    public bool IsStoryLocked(MongoId profileId)
    {
        return profileHelper.IsStoryLocked(profileId);
    }

    /// <summary>
    ///     Get every story chapter with the player's progress. Nothing in the profile changes
    /// </summary>
    /// <param name="profileId">Profile to read</param>
    /// <returns>Chapters in the order of the game's journal</returns>
    public List<StoryChapterInfo> GetChapters(MongoId profileId)
    {
        var pmc = GetPmc(profileId);
        List<StoryChapterInfo> chapters = [];
        foreach (var chapterId in GetChapterIds())
        {
            var chapterState = GetRecordState(pmc, chapterId) ?? StoryState.Locked;
            List<StoryTaskInfo> tasks = [];
            foreach (var taskId in mainStoryChapterHelper.ChapterTasks(chapterId))
            {
                if (
                    mainStoryChapterHelper.IsAvailableTask(taskId)
                    && !mainStoryChapterHelper.OnlyShowsMessage(taskId)
                    && !questAvailabilityHelper.QuestIsForOtherSide(pmc.Info?.Side, taskId)
                )
                {
                    var task = templateTable.Quests[taskId];
                    var state = GetTaskState(pmc, chapterId, task);
                    tasks.Add(
                        new StoryTaskInfo(
                            taskId.ToString(),
                            GetObjectives(task),
                            task.TraderId == Traders.STORYLINE ? null : questCatalogService.Trader(task.TraderId.ToString()).Name,
                            state,
                            chapterState != StoryState.Completed
                                && state is StoryState.Started or StoryState.Open or StoryState.Waiting
                                && !IsLeftToPlayer(taskId)
                        )
                    );
                }
            }

            List<StoryRouteInfo> routes = [];
            var playerEndsIt = false;
            var atLastMission = false;
            foreach (var route in StoryRoutes.For(chapterId))
            {
                routes.Add(new StoryRouteInfo(route.Id, route.LabelKey, GetRouteState(pmc, route)));
                playerEndsIt |= route.Finisher is not null;
                atLastMission |= route.Finisher is not null && IsRunning(pmc, route.Finisher.Value);
            }

            var image = templateTable.Quests[chapterId].Image;
            chapters.Add(
                new StoryChapterInfo(
                    chapterId.ToString(),
                    GetChapterName(chapterId),
                    string.IsNullOrWhiteSpace(image) ? null : image.TrimStart('/'),
                    chapterState,
                    tasks,
                    playerEndsIt,
                    atLastMission,
                    routes
                )
            );
        }

        return chapters;
    }

    /// <summary>
    ///     Finish one task that is running or on offer, with its rewards, and start what follows it
    /// </summary>
    /// <param name="profileId">Profile to change</param>
    /// <param name="taskId">Task to finish</param>
    public async Task FinishTaskAsync(MongoId profileId, MongoId taskId)
    {
        var chapterId = mainStoryChapterHelper.ChapterOf(taskId);
        if (chapterId is null)
        {
            throw new InvalidOperationException("This quest is not part of the story.");
        }

        // Only the game's own escape from Terminal records the ending
        if (IsLeftToPlayer(taskId))
        {
            throw new InvalidOperationException("The player has to play the last mission themselves.");
        }

        await ChangeAsync(
            profileId,
            pmc =>
            {
                if (!OpenTask(profileId, pmc, taskId))
                {
                    throw new InvalidOperationException("This task isn't open for the player yet.");
                }

                Complete(profileId, pmc, taskId);
                FinishWaitingQuests(profileId, pmc, null);

                return true;
            },
            GetChapterName(chapterId.Value),
            GetTitle(taskId)
        );
    }

    /// <summary>
    ///     Play a chapter to its end, or to the last mission of an ending. It stops early where the player's level or
    ///     traders hold it back
    /// </summary>
    /// <param name="profileId">Profile to change</param>
    /// <param name="routeId">Route to play</param>
    /// <returns>How far the chapter got</returns>
    public async Task<StoryPlayResult> FinishChapterAsync(MongoId profileId, string routeId)
    {
        var route = StoryRoutes.All.FirstOrDefault(entry => entry.Id == routeId);
        if (route is null)
        {
            throw new InvalidOperationException("The story has no such route.");
        }

        return await ChangeAsync(
            profileId,
            pmc =>
            {
                var state = GetRouteState(pmc, route);
                if (state == StoryRouteState.Missing)
                {
                    throw new InvalidOperationException("The server has no data for this ending.");
                }

                if (state == StoryRouteState.Closed)
                {
                    throw new InvalidOperationException("The player already picked something else in this chapter.");
                }

                var result = Play(profileId, pmc, route);
                if (result.Done && route.MailedItem is not null)
                {
                    mailSendService.SendSystemMessageToPlayer(
                        profileId,
                        "You need this to escape from Terminal.",
                        [new Item { Id = new MongoId(), Template = route.MailedItem.Value }],
                        30 * SecondsPerDay
                    );
                }

                return result;
            },
            GetChapterName(route.ChapterId),
            null
        );
    }

    /// <summary>
    ///     Get the newest change to the player's story
    /// </summary>
    /// <param name="profileId">Profile to look up</param>
    /// <returns>The change, or null when there is none</returns>
    public StoryUndoInfo? GetLastChange(MongoId profileId)
    {
        var entries = storyUndoStore.Load(profileId);
        if (entries.Count == 0)
        {
            return null;
        }

        var last = entries[^1];

        return new StoryUndoInfo(last.Chapter, last.Task, last.Time, HasPlayedSince(GetPmc(profileId), last));
    }

    /// <summary>
    ///     Put the story back to where it was before the newest change. The player keeps the rewards they got
    /// </summary>
    /// <param name="profileId">Profile to change</param>
    public async Task UndoAsync(MongoId profileId)
    {
        await _changes.WaitAsync();
        try
        {
            var pmc = GetEditablePmc(profileId);
            var entries = storyUndoStore.Load(profileId);
            if (entries.Count == 0)
            {
                throw new InvalidOperationException("There is nothing to undo.");
            }

            var last = entries[^1];
            if (HasPlayedSince(pmc, last))
            {
                throw new InvalidOperationException("The player has played on since then, so you can't undo this anymore.");
            }

            Restore(pmc, last);
            entries.RemoveAt(entries.Count - 1);
            await saveServer.SaveProfileAsync(profileId);
            await storyUndoStore.SaveAsync(profileId, entries);
            await ReloadGameAsync(profileId);
        }
        finally
        {
            _changes.Release();
        }
    }

    // The quest code walks every quest on each step, which would freeze the page on its own thread
    private async Task<T> ChangeAsync<T>(MongoId profileId, Func<PmcData, T> change, string chapter, string? task)
    {
        await _changes.WaitAsync();
        try
        {
            var pmc = GetEditablePmc(profileId);
            if (profileHelper.IsStoryLocked(profileId))
            {
                throw new InvalidOperationException("The game hides the story from this profile until the player wipes it.");
            }

            return await Task.Run(async () =>
            {
                pmc.Quests ??= [];
                pmc.Variables ??= [];
                pmc.CompletableItems ??= [];
                pmc.QuestNotes ??= [];
                var before = new StorySnapshot(pmc, jsonUtil);
                T result;
                try
                {
                    result = change(pmc);
                }
                catch
                {
                    Restore(pmc, before.GetChanges(pmc, chapter, task, timeUtil.GetTimeStamp()));
                    throw;
                }
                finally
                {
                    // The game never asked for these changes, and its next action would otherwise send them
                    eventOutputHolder.ResetOutput(profileId);
                }

                var entries = storyUndoStore.Load(profileId);
                if (entries.Count > 0 && HasPlayedSince(before.ToProfile(), entries[^1]))
                {
                    entries.Clear();
                }

                entries.Add(before.GetChanges(pmc, chapter, task, timeUtil.GetTimeStamp()));
                await saveServer.SaveProfileAsync(profileId);
                await storyUndoStore.SaveAsync(profileId, entries);
                await ReloadGameAsync(profileId);

                return result;
            });
        }
        finally
        {
            _changes.Release();
        }
    }

    private StoryPlayResult Play(MongoId profileId, PmcData pmc, StoryRoute route)
    {
        var tasks = mainStoryChapterHelper.ChapterTasks(route.ChapterId);
        var finished = 0;
        var lastTask = string.Empty;
        var waits = 0;
        for (var step = 0; step < MaxSteps && pmc.GetQuestStatus(route.ChapterId) != QuestStatusEnum.Success; step++)
        {
            HoldTalks(pmc, route);
            FinishWaitingQuests(profileId, pmc, route);
            var shown = questHelper.GetClientQuests(profileId);

            var next = GetNextTask(pmc, tasks, route);
            if (next != default)
            {
                Complete(profileId, pmc, next);
                finished++;
                lastTask = GetTitle(next);
                continue;
            }

            // A task the choice leaves unfinished still has to start, other tasks wait for that
            var offered = shown.FirstOrDefault(quest => tasks.Contains(quest.Id) && IsOffered(pmc, quest));
            if (offered is not null)
            {
                Accept(profileId, pmc, offered.Id);
                continue;
            }

            var helper = route.Helpers.FirstOrDefault(questId => IsRunning(pmc, questId));
            if (helper != default)
            {
                Complete(profileId, pmc, helper);
                continue;
            }

            if (waits < MaxWaits && tasks.Any(taskId => pmc.GetQuestStatus(taskId) == QuestStatusEnum.AvailableAfter))
            {
                PassTime(pmc, SecondsPerDay);
                waits++;
                continue;
            }

            var refused = route.Fails.FirstOrDefault(questId => IsRunning(pmc, questId));
            if (refused != default)
            {
                Fail(profileId, pmc, refused);
                continue;
            }

            var note = route.Notes.FirstOrDefault(questId =>
                pmc.GetQuestStatus(questId) is QuestStatusEnum.Locked or QuestStatusEnum.AvailableForStart
            );
            if (note != default && pmc.GetQuestStatus(route.ChapterId) != QuestStatusEnum.Success)
            {
                Accept(profileId, pmc, note);
                continue;
            }

            break;
        }

        questHelper.GetClientQuests(profileId);
        if (finished == 0)
        {
            if (IsDone(pmc, route))
            {
                throw new InvalidOperationException("Only the last mission is left, and the player has to play it themselves.");
            }

            throw new InvalidOperationException(
                "The player can't start this chapter yet. They need a higher level or have to finish earlier story tasks first."
            );
        }

        return new StoryPlayResult(IsDone(pmc, route), finished, lastTask);
    }

    // Finishing a task ahead of the side tasks it names would keep those from starting
    private MongoId GetNextTask(PmcData pmc, List<MongoId> tasks, StoryRoute route)
    {
        MongoId fallback = default;
        foreach (var taskId in tasks)
        {
            if (
                IsLeftToPlayer(taskId)
                || route.NotTaken.Contains(taskId)
                || route.Fails.Contains(taskId)
                || !IsRunning(pmc, taskId)
                || WaitsForQuestsOnly(taskId)
            )
            {
                continue;
            }

            if (QuestConditionsMet(pmc, templateTable.Quests[taskId].Conditions.AvailableForFinish ?? []))
            {
                return taskId;
            }

            if (fallback == default)
            {
                fallback = taskId;
            }
        }

        return fallback;
    }

    private static bool IsDone(PmcData pmc, StoryRoute route)
    {
        return pmc.GetQuestStatus(route.ChapterId) == QuestStatusEnum.Success
            || (route.Finisher is not null && IsRunning(pmc, route.Finisher.Value));
    }

    // The last mission of an ending, or a task that only finishes after it
    private bool IsLeftToPlayer(MongoId taskId)
    {
        var conditions = templateTable.Quests.GetValueOrDefault(taskId)?.Conditions.AvailableForFinish ?? [];
        foreach (var route in StoryRoutes.All)
        {
            if (
                route.Finisher is not null
                && (route.Finisher == taskId || conditions.Any(condition => condition.IsQuestConditionOn(route.Finisher.Value)))
            )
            {
                return true;
            }
        }

        return false;
    }

    private static void HoldTalks(PmcData pmc, StoryRoute route)
    {
        foreach (var talk in route.Talks)
        {
            if (pmc.GetQuestStatus(talk.QuestId) == talk.Status)
            {
                pmc.Variables!.TryAdd(talk.VariableId, talk.Value);
            }
        }
    }

    // The game finishes quests that only wait for other quests by itself
    private void FinishWaitingQuests(MongoId profileId, PmcData pmc, StoryRoute? route)
    {
        for (var step = 0; step < MaxSteps; step++)
        {
            questHelper.GetClientQuests(profileId);
            var done = pmc.Quests!.FirstOrDefault(record =>
                record.Status is QuestStatusEnum.Started or QuestStatusEnum.AvailableForFinish
                && route?.NotTaken.Contains(record.QId) != true
                && !mainStoryChapterHelper.IsStoryChapter(record.QId)
                && WaitsForQuestsOnly(record.QId)
                && IsStoryQuest(record.QId)
                && QuestConditionsMet(pmc, templateTable.Quests[record.QId].Conditions.AvailableForFinish)
            );
            if (done is null)
            {
                return;
            }

            Complete(profileId, pmc, done.QId);
        }
    }

    private bool HiddenVariablesMet(PmcData pmc, MongoId questId)
    {
        var quest = templateTable.Quests.GetValueOrDefault(questId);
        var conditions = quest?.Conditions.AvailableForFinish ?? [];

        return quest?.NotDisplayedQuest == true
            && conditions.Count > 0
            && conditions.All(condition =>
                condition.ConditionType == "GlobalVariableValue"
                && condition.Target?.Item is not null
                && mainStoryChapterHelper.GetVariableValue(pmc, new MongoId(condition.Target.Item)) >= (condition.Value ?? 0)
            );
    }

    private bool OpenTask(MongoId profileId, PmcData pmc, MongoId taskId)
    {
        var waiting = pmc.Quests!.FirstOrDefault(record => record.QId == taskId && record.Status == QuestStatusEnum.AvailableAfter);
        if (waiting is not null)
        {
            PassTime(pmc, Math.Max(0, (waiting.AvailableAfter ?? 0) - timeUtil.GetTimeStamp()) + 1);
        }

        var shown = questHelper.GetClientQuests(profileId).FirstOrDefault(quest => quest.Id == taskId);
        if (!IsRunning(pmc, taskId) && shown is not null && IsOffered(pmc, shown))
        {
            Accept(profileId, pmc, taskId);
        }

        return IsRunning(pmc, taskId);
    }

    private void Accept(MongoId profileId, PmcData pmc, MongoId questId)
    {
        questController.AcceptQuest(pmc, new AcceptQuestRequestData { QuestId = questId }, profileId);
    }

    private void Complete(MongoId profileId, PmcData pmc, MongoId questId)
    {
        var conditions = templateTable.Quests.GetValueOrDefault(questId)?.Conditions.AvailableForFinish ?? [];
        SetTalkVariables(pmc, conditions);
        RaiseStanding(pmc, conditions);
        AddObjectiveNotes(pmc, conditions);

        // Finishing the task first would close a chapter whose next task waits for one of these
        foreach (var record in pmc.Quests!.ToList())
        {
            if (record.QId != questId && IsRunning(pmc, record.QId) && HiddenVariablesMet(pmc, record.QId))
            {
                HandIn(profileId, pmc, record.QId);
            }
        }

        HandIn(profileId, pmc, questId);
    }

    private void HandIn(MongoId profileId, PmcData pmc, MongoId questId)
    {
        questController.CompleteQuest(
            pmc,
            new CompleteQuestRequestData
            {
                Action = "QuestComplete",
                QuestId = questId,
                RemoveExcessItems = false,
            },
            profileId
        );
    }

    private void Fail(MongoId profileId, PmcData pmc, MongoId questId)
    {
        SetTalkVariables(pmc, templateTable.Quests[questId].Conditions.Fail ?? []);
        questHelper.FailQuest(pmc, new FailQuestRequestData { QuestId = questId, RemoveExcessItems = false }, profileId);
    }

    // Later tasks open at the standing this task asks the player to reach
    private static void RaiseStanding(PmcData pmc, List<QuestCondition> conditions)
    {
        foreach (var condition in conditions)
        {
            if (
                condition.ConditionType != "TraderStanding"
                || condition.CompareMethod is not (">=" or ">")
                || condition.Target?.Item is null
                || pmc.TradersInfo?.TryGetValue(condition.Target.Item, out var trader) != true
            )
            {
                continue;
            }

            var needed = (condition.Value ?? 0) + (condition.CompareMethod == ">" ? 0.01 : 0);
            if ((trader!.Standing ?? 0) < needed)
            {
                trader.Standing = needed;
            }
        }
    }

    // The game adds missing ones when it reloads, which puts them after the note for finishing the task
    private static void AddObjectiveNotes(PmcData pmc, List<QuestCondition> conditions)
    {
        foreach (var condition in conditions)
        {
            if (condition.QuestNoteId is not null)
            {
                pmc.QuestNotes!.TryAdd(condition.QuestNoteId.Value, false);
            }
        }
    }

    // Later tasks and dialogue lines read the variables the skipped dialogue would have set
    private void SetTalkVariables(PmcData pmc, List<QuestCondition> conditions)
    {
        foreach (var condition in conditions)
        {
            if (condition.ConditionType != "GlobalVariableValue" || condition.Target?.Item is null)
            {
                continue;
            }

            MongoId variableId = new(condition.Target.Item);
            var value = (int)(condition.Value ?? 0) + (condition.CompareMethod == ">" ? 1 : 0);

            // A group has no value of its own
            if (!templateTable.VariableGroups.Any(group => group.Id == variableId) && pmc.Variables!.GetValueOrDefault(variableId) < value)
            {
                pmc.Variables[variableId] = value;
            }
        }
    }

    // Story timers count from when earlier tasks finished
    private void PassTime(PmcData pmc, long seconds)
    {
        foreach (var record in pmc.Quests!)
        {
            if (!IsStoryQuest(record.QId))
            {
                continue;
            }

            foreach (var status in record.StatusTimers.Keys.ToList())
            {
                record.StatusTimers[status] -= seconds;
            }

            record.StartTime -= seconds;
            if (record.AvailableAfter is not null)
            {
                record.AvailableAfter -= seconds;
            }
        }
    }

    private StoryState GetTaskState(PmcData pmc, MongoId chapterId, Quest task)
    {
        return GetRecordState(pmc, task.Id) ?? (IsTaskOpen(pmc, chapterId, task) ? StoryState.Open : StoryState.Locked);
    }

    private StoryState? GetRecordState(PmcData pmc, MongoId questId)
    {
        var record = pmc.Quests?.FirstOrDefault(quest => quest.QId == questId);

        return record?.Status switch
        {
            QuestStatusEnum.Success => StoryState.Completed,
            QuestStatusEnum.Started or QuestStatusEnum.AvailableForFinish => StoryState.Started,
            QuestStatusEnum.AvailableAfter => record.AvailableAfter > timeUtil.GetTimeStamp() ? StoryState.Waiting : StoryState.Open,
            QuestStatusEnum.FailRestartable => StoryState.Open,
            QuestStatusEnum.Fail or QuestStatusEnum.MarkedAsFailed or QuestStatusEnum.Expired => StoryState.Failed,
            _ => null,
        };
    }

    // The quest list knows this too, but asking for it starts quests
    private bool IsTaskOpen(PmcData pmc, MongoId chapterId, Quest task)
    {
        if (
            pmc.GetQuestStatus(chapterId) == QuestStatusEnum.Success
            || mainStoryChapterHelper.FailConditionsMet(pmc, task)
            || !mainStoryChapterHelper.HiddenGateMet(task.Id, pmc)
            || !mainStoryChapterHelper.GlobalVariableRequirementsMet(task, pmc)
            || !questAvailabilityHelper.PlayerLevelFulfillsQuestRequirement(task, pmc.Info?.Level ?? 1)
        )
        {
            return false;
        }

        var start = task.Conditions.AvailableForStart ?? [];
        if (start.Any(condition => condition.ConditionType == "Quest"))
        {
            return QuestConditionsMet(pmc, start);
        }

        return pmc.GetQuestStatus(chapterId) == QuestStatusEnum.Started
            && (
                mainStoryChapterHelper.PredecessorCompleted(pmc, chapterId, task.Id)
                || (mainStoryChapterHelper.AcceptedInDialogue(task.Id) && mainStoryChapterHelper.AwaitedByRunningTask(pmc, task.Id))
            );
    }

    private StoryRouteState GetRouteState(PmcData pmc, StoryRoute route)
    {
        if (route.Finisher is not null && !mainStoryChapterHelper.IsAvailableTask(route.Finisher.Value))
        {
            return StoryRouteState.Missing;
        }

        if (
            route.Taken.Any(taskId => pmc.GetQuestStatus(taskId) == QuestStatusEnum.Fail)
            || route.NotTaken.Any(taskId => pmc.GetQuestStatus(taskId) == QuestStatusEnum.Success)
        )
        {
            return StoryRouteState.Closed;
        }

        foreach (var talk in route.Talks)
        {
            var value = pmc.Variables?.GetValueOrDefault(talk.VariableId) ?? 0;
            if (talk.IsChoice && value != 0 && value != talk.Value)
            {
                return StoryRouteState.Closed;
            }
        }

        return StoryRouteState.Open;
    }

    // The player can try a FailRestartable task again
    private static bool IsRunning(PmcData pmc, MongoId questId)
    {
        return pmc.GetQuestStatus(questId)
            is QuestStatusEnum.Started
                or QuestStatusEnum.AvailableForFinish
                or QuestStatusEnum.FailRestartable;
    }

    private bool IsOffered(PmcData pmc, Quest quest)
    {
        return quest.SptStatus == QuestStatusEnum.AvailableForStart
            || (quest.SptStatus == QuestStatusEnum.AvailableAfter && GetRecordState(pmc, quest.Id) == StoryState.Open);
    }

    // Some chapter tasks are not marked as story quests
    private bool IsStoryQuest(MongoId questId)
    {
        return templateTable.Quests.GetValueOrDefault(questId)?.IsStoryQuest == true
            || mainStoryChapterHelper.ChapterOf(questId) is not null;
    }

    private bool WaitsForQuestsOnly(MongoId questId)
    {
        var conditions = templateTable.Quests.GetValueOrDefault(questId)?.Conditions.AvailableForFinish ?? [];

        return conditions.Count > 0 && conditions.All(condition => condition.ConditionType == "Quest");
    }

    private static bool QuestConditionsMet(PmcData pmc, List<QuestCondition> conditions)
    {
        foreach (var condition in conditions)
        {
            if (condition.ConditionType != "Quest")
            {
                continue;
            }

            var targets = condition.Target?.List ?? (condition.Target?.Item is string target ? [target] : []);
            if (!targets.Any(questId => condition.Status?.Contains(pmc.GetQuestStatus(new MongoId(questId))) == true))
            {
                return false;
            }
        }

        return true;
    }

    // A task that only waited for its timer opens by itself
    private bool HasPlayedSince(PmcData pmc, StoryUndoEntry entry)
    {
        foreach (var quest in entry.Quests)
        {
            if (!IsStoryQuest(quest.Id))
            {
                continue;
            }

            var current = pmc.Quests?.FirstOrDefault(record => record.QId == quest.Id)?.Status;
            var opened =
                quest.After == QuestStatusEnum.AvailableAfter && current is QuestStatusEnum.AvailableForStart or QuestStatusEnum.Started;
            if (current != quest.After && !opened)
            {
                return true;
            }
        }

        return false;
    }

    private static void Restore(PmcData pmc, StoryUndoEntry entry)
    {
        foreach (var quest in entry.Quests)
        {
            pmc.Quests!.RemoveAll(record => record.QId == quest.Id);
            if (quest.Before is not null)
            {
                pmc.Quests.Add(quest.Before);
            }
        }

        RestoreValues(pmc.Variables!, entry.Variables);
        RestoreValues(pmc.CompletableItems!, entry.CompletableItems);
        RestoreValues(pmc.QuestNotes!, entry.QuestNotes);

        // The journal lists notes in this order, and new ones would fill the gaps that removed ones leave
        pmc.QuestNotes = new Dictionary<MongoId, bool>(pmc.QuestNotes!);
    }

    private static void RestoreValues<T>(Dictionary<MongoId, T> values, Dictionary<MongoId, T?> before)
        where T : struct
    {
        foreach (var (id, value) in before)
        {
            if (value is null)
            {
                values.Remove(id);
            }
            else
            {
                values[id] = value.Value;
            }
        }
    }

    private async Task ReloadGameAsync(MongoId profileId)
    {
        if (!profileEditorService.IsOnline(profileId))
        {
            return;
        }

        // The game applies nothing for this notification and reloads the profile and quests instead
        await notificationSendHelper.SendMessageAsync(
            profileId,
            new WsProfileChangeEvent
            {
                EventIdentifier = new MongoId(),
                EventType = NotificationEventType.ExamineAllItems,
                Changes = [],
            }
        );
    }

    private PmcData GetEditablePmc(MongoId profileId)
    {
        if (saveServer.IsProfileInvalidOrUnloadable(profileId))
        {
            throw new InvalidOperationException("The server had trouble loading this profile, so it won't save changes to it.");
        }

        // The raid end writes its own quest list back
        if (profileEditorService.IsInRaid(profileId))
        {
            throw new InvalidOperationException("The player is in a raid. You can change their story once they are back.");
        }

        return GetPmc(profileId);
    }

    private PmcData GetPmc(MongoId profileId)
    {
        var pmc = saveServer.GetProfile(profileId).CharacterData?.PmcData;
        if (pmc?.Info is null)
        {
            throw new InvalidOperationException("This profile has no character yet.");
        }

        return pmc;
    }

    private List<MongoId> GetChapterIds()
    {
        List<MongoId> chapterIds = [];
        foreach (var note in templateTable.MainQuestNotes)
        {
            MongoId chapterId = new(note.ChapterId);
            if (!chapterIds.Contains(chapterId) && templateTable.Quests.ContainsKey(chapterId))
            {
                chapterIds.Add(chapterId);
            }
        }

        return chapterIds;
    }

    private List<string> GetObjectives(Quest task)
    {
        List<string> objectives = [];
        foreach (var condition in task.Conditions.AvailableForFinish ?? [])
        {
            var text = Texts.GetValueOrDefault(condition.Id.ToString());
            if (!string.IsNullOrWhiteSpace(text))
            {
                objectives.Add(text);
            }
        }

        return objectives;
    }

    private string GetTitle(MongoId taskId)
    {
        return GetObjectives(templateTable.Quests[taskId]).FirstOrDefault() ?? taskId.ToString();
    }

    private string GetChapterName(MongoId chapterId)
    {
        var name = Texts.GetValueOrDefault($"{chapterId} name");

        return string.IsNullOrWhiteSpace(name) ? chapterId.ToString() : name;
    }

    private sealed class StorySnapshot
    {
        private readonly JsonUtil _jsonUtil;
        private readonly Dictionary<MongoId, string> _quests = [];
        private readonly Dictionary<MongoId, int> _variables;
        private readonly Dictionary<MongoId, bool> _completableItems;
        private readonly Dictionary<MongoId, bool> _questNotes;

        public StorySnapshot(PmcData pmc, JsonUtil jsonUtil)
        {
            _jsonUtil = jsonUtil;
            _variables = new Dictionary<MongoId, int>(pmc.Variables!);
            _completableItems = new Dictionary<MongoId, bool>(pmc.CompletableItems!);
            _questNotes = new Dictionary<MongoId, bool>(pmc.QuestNotes!);
            foreach (var record in pmc.Quests!)
            {
                _quests.TryAdd(record.QId, jsonUtil.Serialize(record)!);
            }
        }

        public PmcData ToProfile()
        {
            List<QuestStatus> quests = [];
            foreach (var json in _quests.Values)
            {
                quests.Add(_jsonUtil.Deserialize<QuestStatus>(json)!);
            }

            return new PmcData { Quests = quests };
        }

        public StoryUndoEntry GetChanges(PmcData pmc, string chapter, string? task, long time)
        {
            List<StoryUndoQuest> quests = [];
            HashSet<MongoId> seen = [];
            foreach (var record in pmc.Quests!)
            {
                if (!seen.Add(record.QId))
                {
                    continue;
                }

                var before = _quests.GetValueOrDefault(record.QId);
                if (before is null)
                {
                    quests.Add(new StoryUndoQuest(record.QId, null, record.Status));
                }
                else if (before != _jsonUtil.Serialize(record))
                {
                    quests.Add(new StoryUndoQuest(record.QId, _jsonUtil.Deserialize<QuestStatus>(before), record.Status));
                }
            }

            foreach (var (questId, before) in _quests)
            {
                if (!seen.Contains(questId))
                {
                    quests.Add(new StoryUndoQuest(questId, _jsonUtil.Deserialize<QuestStatus>(before), null));
                }
            }

            return new StoryUndoEntry
            {
                Chapter = chapter,
                Task = task,
                Time = time,
                Quests = quests,
                Variables = GetChangedValues(_variables, pmc.Variables!),
                CompletableItems = GetChangedValues(_completableItems, pmc.CompletableItems!),
                QuestNotes = GetChangedValues(_questNotes, pmc.QuestNotes!),
            };
        }

        private static Dictionary<MongoId, T?> GetChangedValues<T>(Dictionary<MongoId, T> before, Dictionary<MongoId, T> after)
            where T : struct
        {
            Dictionary<MongoId, T?> changed = [];
            foreach (var (id, value) in after)
            {
                if (!before.TryGetValue(id, out var old))
                {
                    changed[id] = null;
                }
                else if (!old.Equals(value))
                {
                    changed[id] = old;
                }
            }

            foreach (var (id, value) in before)
            {
                if (!after.ContainsKey(id))
                {
                    changed[id] = value;
                }
            }

            return changed;
        }
    }
}
