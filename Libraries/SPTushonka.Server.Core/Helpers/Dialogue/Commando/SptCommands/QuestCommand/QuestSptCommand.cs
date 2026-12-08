using System.Text.RegularExpressions;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Dialog;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Eft.Quests;
using SPTarkov.Server.Core.Models.Eft.Ws;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Routers;
using SPTarkov.Server.Core.Services.Commerce;

namespace SPTarkov.Server.Core.Helpers.Dialogue.Commando.SptCommands.QuestCommand;

[Injectable]
public class QuestSptCommand(
    MailSendService mailSendService,
    ProfileHelper profileHelper,
    QuestHelper questHelper,
    QuestMessageHelper questMessageHelper,
    MainStoryChapterHelper mainStoryChapterHelper,
    NotificationSendHelper notificationSendHelper,
    EventOutputHolder eventOutputHolder
) : ISptCommand
{
    protected static readonly Regex _commandRegex = new(@"^spt quest (?<command>list|finish)( (?<questId>[a-fA-F0-9]{24}))?$");

    public string Command
    {
        get { return "quest"; }
    }

    public string CommandHelp
    {
        get
        {
            return "spt quest\n========\nLists the story tasks the profile has started, or hands in a started quest the way the game does. "
                + "The game reloads the profile afterwards.\n\n\tspt quest list\n\n\tspt quest finish [quest id]\n\t\tEx: spt quest "
                + "finish 67bdf8c066ca1d79a202463a";
        }
    }

    public ValueTask<string> PerformAction(UserDialogInfo commandHandler, MongoId sessionId, SendMessageRequest request)
    {
        var match = _commandRegex.Match(request.Text);
        var pmcData = profileHelper.GetPmcProfile(sessionId);
        if (!match.Success || pmcData?.Quests is null)
        {
            mailSendService.SendUserMessageToPlayer(sessionId, commandHandler, "Invalid use of quest command. Use 'help' for more information.");

            return new ValueTask<string>(request.DialogId);
        }

        var message = match.Groups["command"].Value switch
        {
            "finish" when match.Groups["questId"].Success => FinishQuest(sessionId, pmcData, new MongoId(match.Groups["questId"].Value)),
            "list" => ListStartedStoryTasks(pmcData),
            _ => "Invalid use of quest command, the quest id is missing. Use 'help' for more information.",
        };

        mailSendService.SendUserMessageToPlayer(sessionId, commandHandler, message);

        return new ValueTask<string>(request.DialogId);
    }

    /// <summary>
    ///     List the story tasks a profile has started, leaving out chapters because the server completes those itself
    /// </summary>
    /// <param name="pmcData">Profile to list the tasks of</param>
    /// <returns>Message with one task per line</returns>
    protected string ListStartedStoryTasks(PmcData pmcData)
    {
        var tasks = new List<string>();
        foreach (var questStatus in pmcData.Quests!)
        {
            if (
                questStatus.Status is not (QuestStatusEnum.Started or QuestStatusEnum.AvailableForFinish)
                || mainStoryChapterHelper.IsStoryChapter(questStatus.QId)
            )
            {
                continue;
            }

            var quest = questHelper.GetQuestFromDb(questStatus.QId, pmcData);
            if (quest?.IsStoryQuest != true)
            {
                continue;
            }

            var chapterId = mainStoryChapterHelper.ChapterOf(quest.Id);
            var chapter = chapterId is null ? null : questHelper.GetQuestFromDb(chapterId.Value, pmcData);
            tasks.Add($"{quest.Id} {GetName(quest)} ({GetName(chapter)})");
        }

        return tasks.Count == 0 ? "No story task is started." : string.Join("\n", tasks);
    }

    /// <summary>
    ///     Hand in a started quest and make the game reload the profile to show the result
    /// </summary>
    /// <param name="sessionId">Session/player id</param>
    /// <param name="pmcData">Profile the quest belongs to</param>
    /// <param name="questId">Quest to hand in</param>
    /// <returns>Message describing the outcome</returns>
    protected string FinishQuest(MongoId sessionId, PmcData pmcData, MongoId questId)
    {
        if (pmcData.GetQuestStatus(questId) is not (QuestStatusEnum.Started or QuestStatusEnum.AvailableForFinish))
        {
            return $"Quest {questId} is not started.";
        }

        var name = GetName(questHelper.GetQuestFromDb(questId, pmcData));

        questHelper.CompleteQuest(
            pmcData,
            new CompleteQuestRequestData
            {
                Action = "CompleteQuest",
                QuestId = questId,
                RemoveExcessItems = false,
            },
            sessionId
        );

        // The game never receives this output, and the next inventory action would otherwise send it
        eventOutputHolder.ResetOutput(sessionId);

        // The game applies nothing for this notification and reloads the profile and quests instead
        _ = notificationSendHelper.SendMessageAsync(
            sessionId,
            new WsProfileChangeEvent
            {
                EventIdentifier = new MongoId(),
                EventType = NotificationEventType.ExamineAllItems,
                Changes = [],
            }
        );

        return $"Handed in {questId} {name}. The game reloads the profile to show it.";
    }

    /// <summary>
    ///     Get the name the game shows for a quest
    /// </summary>
    /// <param name="quest">Quest to name</param>
    /// <returns>Quest name, or a placeholder for the many story quests that ship without one</returns>
    protected string GetName(Models.Eft.Common.Tables.Quest? quest)
    {
        var name = quest is null ? "" : questMessageHelper.GetQuestMessageText(quest, quest.Name);

        return string.IsNullOrEmpty(name) ? "unnamed" : name;
    }
}
