using NUnit.Framework;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Server;

namespace UnitTests.Tests.Helpers;

[TestFixture]
public class NotificationSendHelperTests
{
    [Test]
    public async Task SendMessageToPlayerAsync_SameSender_AppendsBothMessagesToOneDialog()
    {
        var services = DI.GetInstance();
        var helper = services.GetService<NotificationSendHelper>();
        var saveServer = services.GetService<SaveServer>();
        var notifications = services.GetService<NotificationService>();
        var sessionId = new MongoId();
        var sender = new UserDialogInfo { Id = new MongoId() };
        var profile = new SptProfile
        {
            ProfileInfo = new Info { ProfileId = sessionId },
            DialogueRecords = [],
        };
        saveServer.AddProfile(profile);

        try
        {
            await helper.SendMessageToPlayerAsync(sessionId, sender, "First", MessageType.UserMessage);
            await helper.SendMessageToPlayerAsync(sessionId, sender, "Second", MessageType.UserMessage);

            Assert.That(profile.DialogueRecords, Has.Count.EqualTo(1));
            var dialog = profile.DialogueRecords[sender.Id];
            Assert.That(dialog.Messages!.Select(message => message.Text), Is.EqualTo(new[] { "First", "Second" }));
            Assert.That(dialog.New, Is.EqualTo(2));
            Assert.That(notifications.GetMessageFromQueue(sessionId), Has.Count.EqualTo(2));
        }
        finally
        {
            notifications.GetMessageQueue().Remove(sessionId);
            saveServer.DeleteProfileById(sessionId);
        }
    }
}
