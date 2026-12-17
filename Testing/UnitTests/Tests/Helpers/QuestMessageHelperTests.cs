using NUnit.Framework;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Eft.Quests;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;

namespace UnitTests.Tests.Helpers;

[TestFixture]
public class QuestMessageHelperTests
{
    private const string ItsYoursNow = "68fa00bda5ef093c440fb0ba 0";
    private const string ObtainTheTicket = "68e2ecfeb88d405a420774f5";
    private const string ElektronikKeyTask = "67bc9eda1d99d6ebe5014b65";
    private static readonly MongoId RfidManual = new("689b4f338dbf3fd40f0bc778");
    private static readonly MongoId DebtorFinisher = new("67c9877aff0329206209cb67");
    private static readonly MongoId SaviorFinisher = new("67bdf8c066ca1d79a202463a");
    private static readonly MongoId ReprogrammedKeycard = new("67c033719dacd7c19f0f9f46");

    private QuestMessageHelper _questMessageHelper = default!;
    private DialogueController _dialogueController = default!;
    private TemplateTable _templateTable = default!;
    private MongoId _sessionId;
    private SptProfile _profile = default!;
    private PmcData _pmc = default!;

    [SetUp]
    public async Task Setup()
    {
        _questMessageHelper = DI.GetInstance().GetService<QuestMessageHelper>();
        _dialogueController = DI.GetInstance().GetService<DialogueController>();
        _templateTable = DI.GetInstance().GetService<TemplateTable>();
        _sessionId = await DeveloperProfile.Create("Bear");
        _profile = DI.GetInstance().GetService<SaveServer>().GetProfile(_sessionId);
        _pmc = _profile.CharacterData!.PmcData!;
        _profile.DialogueRecords = [];
    }

    [TearDown]
    public void TearDown()
    {
        DI.GetInstance().GetService<SaveServer>().DeleteProfileById(_sessionId);
    }

    [TestCase(ObtainTheTicket)]
    [TestCase(ElektronikKeyTask)]
    public void SendQuestSuccessMessage_RewardWithoutText_ComesFromTheTraderAndNeverExpires(string questId)
    {
        var quest = _templateTable.Quests[questId];

        _questMessageHelper.SendQuestSuccessMessage(_sessionId, _pmc, quest, [CreateItem(RfidManual)]);

        MongoId[] expectedChats = [quest.TraderId];
        Assert.That(_profile.DialogueRecords!.Keys, Is.EqualTo(expectedChats));
        var message = _profile.DialogueRecords[quest.TraderId].Messages!.Single();
        Assert.That(message.UserId, Is.EqualTo(quest.TraderId));
        Assert.That(message.MessageType, Is.EqualTo(MessageType.QuestSuccess));
        Assert.That(message.TemplateId, Is.EqualTo(ItsYoursNow));
        Assert.That(message.MaxStorageTime, Is.EqualTo(0));
        Assert.That(message.HasRewards, Is.True);
    }

    [Test]
    public void SendQuestSuccessMessage_StorylineRewardLeftForAYear_CanStillBeCollected()
    {
        _questMessageHelper.SendQuestSuccessMessage(_sessionId, _pmc, _templateTable.Quests[ObtainTheTicket], [CreateItem(RfidManual)]);
        _profile.DialogueRecords![Traders.STORYLINE].Messages!.Single().DateTime -= 31536000;

        _dialogueController.Update();

        var attachments = _dialogueController.GetAllAttachments(Traders.STORYLINE, _sessionId)!;
        Assert.That(attachments.HasMessagesWithRewards, Is.True);
        Assert.That(attachments.Messages!.Single().Items!.Data!.Single().Template, Is.EqualTo(RfidManual));
    }

    [Test]
    public void SendQuestSuccessMessage_StorylineRewardWithText_KeepsTheTextAndNeverExpires()
    {
        var quest = _templateTable.Quests[DebtorFinisher];

        _questMessageHelper.SendQuestSuccessMessage(_sessionId, _pmc, quest, [CreateItem(Money.EUROS)]);

        var message = _profile.DialogueRecords![Traders.STORYLINE].Messages!.Single();
        Assert.That(message.TemplateId, Is.EqualTo(quest.SuccessMessageText));
        Assert.That(message.MaxStorageTime, Is.EqualTo(0));
    }

    [Test]
    public void SendQuestFailMessage_StorylineTextWithoutItems_IsNotMailed()
    {
        var quest = _templateTable.Quests[DebtorFinisher];
        Assert.That(_questMessageHelper.GetQuestMessageText(quest, quest.FailMessageText), Is.Not.Empty);

        _questMessageHelper.SendQuestFailMessage(_sessionId, _pmc, quest, []);

        Assert.That(_profile.DialogueRecords, Is.Empty);
    }

    [Test]
    public void SendQuestSuccessMessage_TraderRewardWithText_KeepsTheTextAndExpires()
    {
        var quest = _templateTable.Quests[QuestTpl.SHOOTING_CANS];
        _questMessageHelper.SendQuestSuccessMessage(_sessionId, _pmc, quest, [CreateItem(Money.ROUBLES)]);

        var message = _profile.DialogueRecords![quest.TraderId].Messages!.Single();
        Assert.That(message.TemplateId, Is.EqualTo(quest.SuccessMessageText));
        Assert.That(message.MaxStorageTime, Is.GreaterThan(0));

        message.DateTime -= message.MaxStorageTime + 1;
        Assert.That(_dialogueController.GetAllAttachments(quest.TraderId, _sessionId)!.Messages, Is.Empty);

        _dialogueController.Update();
        Assert.That(message.Items!.Data ?? [], Is.Empty);
    }

    [Test]
    public void AcceptQuest_StorylineStartReward_NeverExpires()
    {
        DI.GetInstance()
            .GetService<QuestController>()
            .AcceptQuest(_pmc, new AcceptQuestRequestData { QuestId = SaviorFinisher }, _sessionId);

        var message = _profile.DialogueRecords![Traders.STORYLINE].Messages!.Single();
        Assert.That(message.Items!.Data!.Select(item => item.Template), Does.Contain(ReprogrammedKeycard));
        Assert.That(message.MaxStorageTime, Is.EqualTo(0));
    }

    private static Item CreateItem(MongoId template)
    {
        return new Item
        {
            Id = new MongoId(),
            Template = template,
            Upd = new Upd { StackObjectsCount = 1 },
        };
    }
}
