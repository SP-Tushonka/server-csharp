using NUnit.Framework;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Dialogue;
using SPTarkov.Server.Core.Helpers.Dialogue.Commando.SptCommands.QuestCommand;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Dialog;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Routers;
using SPTarkov.Server.Core.Servers;

namespace UnitTests.Tests.Services;

[TestFixture]
public class DeveloperProfileTests
{
    private static readonly MongoId SaviorFinisher = new("67bdf8c066ca1d79a202463a");
    private static readonly MongoId SaviorFinisherContainer = new("67c033719dacd7c19f0f9f46");
    private static readonly MongoId OpenChapter = new("68da33fe00868edcb6025ac4");
    private static readonly MongoId OpenChapterLastTask = new("692d64d15848ea322008ffd1");

    [TestCase("Bear")]
    [TestCase("Usec")]
    public async Task CreateProfile_Developer_SideQuestsAreReadyToHandIn(string side)
    {
        var pmc = GetPmc(await DeveloperProfile.Create(side));

        Assert.That(pmc.GetQuestStatus(QuestTpl.DEBUT), Is.EqualTo(QuestStatusEnum.AvailableForFinish));
    }

    [TestCase("Bear")]
    [TestCase("Usec")]
    public async Task CreateProfile_Developer_StoryAndOtherSideQuestsAreNotReady(string side)
    {
        var pmc = GetPmc(await DeveloperProfile.Create(side));
        var questConfig = DI.GetInstance().GetService<QuestConfig>();
        var otherSideQuests = side == "Bear" ? questConfig.UsecOnlyQuests : questConfig.BearOnlyQuests;
        var quests = DI.GetInstance().GetService<TemplateTable>().Quests;

        var wronglyReady = pmc
            .Quests!.Where(quest => quest.Status == QuestStatusEnum.AvailableForFinish)
            .Where(quest =>
                quests[quest.QId].IsStoryQuest == true || quests[quest.QId].InstantComplete || otherSideQuests.Contains(quest.QId)
            )
            .Select(quest => quest.QId)
            .ToList();

        Assert.That(wronglyReady, Is.Empty);
    }

    [Test]
    public async Task CreateProfile_DeveloperBear_StoryAcceptRewardsAreNotGivenAgain()
    {
        var sessionId = await DeveloperProfile.Create("Bear");

        var mailedTemplates = (DI.GetInstance().GetService<SaveServer>().GetProfile(sessionId).DialogueRecords ?? [])
            .Values.SelectMany(dialogue => dialogue.Messages ?? [])
            .SelectMany(message => message.Items?.Data ?? [])
            .Select(item => item.Template);

        Assert.That(mailedTemplates, Does.Not.Contain(SaviorFinisherContainer));
    }

    [TestCase("Bear")]
    [TestCase("Usec")]
    public async Task CreateProfile_Developer_IsUnheardMember(string side)
    {
        var info = GetPmc(await DeveloperProfile.Create(side)).Info!;

        Assert.That(info.GameVersion, Is.EqualTo(GameEditions.UNHEARD));
        Assert.That(info.MemberCategory!.Value.HasFlag(MemberCategory.Unheard), Is.True);
        Assert.That(info.SelectedMemberCategory, Is.EqualTo(MemberCategory.Unheard));
    }

    [Test]
    public async Task QuestCommand_List_ShowsStartedStoryTasksWithoutChapters()
    {
        var sessionId = await DeveloperProfile.Create("Bear");

        var reply = await SendCommand(sessionId, "spt quest list");

        Assert.That(
            reply,
            Does.Contain(SaviorFinisher.ToString()).And.Contain(OpenChapterLastTask.ToString()).And.Not.Contain(OpenChapter.ToString())
        );
    }

    [Test]
    public async Task QuestCommand_FinishStartedTask_IsHandedIn()
    {
        var sessionId = await DeveloperProfile.Create("Bear");

        await SendCommand(sessionId, $"spt quest finish {OpenChapterLastTask}");

        Assert.That(GetPmc(sessionId).GetQuestStatus(OpenChapterLastTask), Is.EqualTo(QuestStatusEnum.Success));
        Assert.That(DI.GetInstance().GetService<EventOutputHolder>().GetOutput(sessionId).ProfileChanges[sessionId].Quests, Is.Empty);
    }

    [Test]
    public async Task QuestCommand_FinishCompletedQuest_ChangesNothing()
    {
        var sessionId = await DeveloperProfile.Create("Bear");
        var completed = GetPmc(sessionId).Quests!.First(quest => quest.Status == QuestStatusEnum.Success).QId;

        var reply = await SendCommand(sessionId, $"spt quest finish {completed}");

        Assert.That(reply, Does.Contain("is not started"));
        Assert.That(GetPmc(sessionId).GetQuestStatus(completed), Is.EqualTo(QuestStatusEnum.Success));
    }

    private static PmcData GetPmc(MongoId sessionId)
    {
        return DI.GetInstance().GetService<SaveServer>().GetProfile(sessionId).CharacterData!.PmcData!;
    }

    private static async Task<string> SendCommand(MongoId sessionId, string text)
    {
        var commando = DI.GetInstance().GetService<CommandoDialogChatBot>().GetChatBot();
        await DI.GetInstance()
            .GetService<QuestSptCommand>()
            .PerformAction(
                commando,
                sessionId,
                new SendMessageRequest
                {
                    DialogId = commando.Id.ToString(),
                    Type = MessageType.UserMessage,
                    Text = text,
                    ReplyTo = "",
                }
            );

        return DI.GetInstance().GetService<SaveServer>().GetProfile(sessionId).DialogueRecords![commando.Id].Messages!.Last().Text!;
    }
}
