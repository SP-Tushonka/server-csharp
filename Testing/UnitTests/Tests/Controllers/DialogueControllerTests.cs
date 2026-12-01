using NUnit.Framework;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Servers;

namespace UnitTests.Tests.Controllers;

[TestFixture]
public class DialogueControllerTests
{
    private DialogueController _controller = default!;
    private SaveServer _saveServer = default!;
    private MongoId _sessionId;

    [SetUp]
    public void Setup()
    {
        _controller = DI.GetInstance().GetService<DialogueController>();
        _saveServer = DI.GetInstance().GetService<SaveServer>();
        _sessionId = new MongoId();
        var dialogues = new Dictionary<MongoId, Dialogue>();
        for (var index = 0; index < 45; index++)
        {
            var dialogue = new Dialogue
            {
                Id = new MongoId(),
                Type = MessageType.NpcTraderMessage,
                Messages =
                [
                    new Message
                    {
                        Id = new MongoId(),
                        MessageType = MessageType.NpcTraderMessage,
                        DateTime = 1000 + index,
                    },
                ],
            };
            dialogues[dialogue.Id] = dialogue;
        }

        _saveServer.AddProfile(
            new SptProfile
            {
                ProfileInfo = new Info { ProfileId = _sessionId },
                DialogueRecords = dialogues,
            }
        );
    }

    [TearDown]
    public void TearDown()
    {
        _saveServer.DeleteProfileById(_sessionId);
    }

    [Test]
    public void GenerateDialogueList_PagesLikeTheClientAsks_EndsWithAShortPage()
    {
        var first = _controller.GenerateDialogueList(_sessionId, 0, 30);
        var second = _controller.GenerateDialogueList(_sessionId, first.Count, 30);
        var third = _controller.GenerateDialogueList(_sessionId, first.Count + second.Count, 30);

        Assert.That(first, Has.Count.EqualTo(30));
        Assert.That(second, Has.Count.EqualTo(15));
        Assert.That(third, Is.Empty);
        Assert.That(first.Concat(second).Select(info => info.Id).Distinct().Count(), Is.EqualTo(45));
        Assert.That(first[0].Message!.DateTime, Is.EqualTo(1044), "newest message first");
    }

    [Test]
    public void GenerateDialogueList_NoLimit_ReturnsEveryDialogue()
    {
        Assert.That(_controller.GenerateDialogueList(_sessionId), Has.Count.EqualTo(45));
    }
}
