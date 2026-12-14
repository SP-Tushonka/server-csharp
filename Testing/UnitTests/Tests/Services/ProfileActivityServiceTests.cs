using NUnit.Framework;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Services.Profile;

namespace UnitTests.Tests.Services;

[TestFixture]
public class ProfileActivityServiceTests
{
    [Test]
    public void InRaid_FollowsRaidStartAndEnd()
    {
        var service = DI.GetInstance().GetService<ProfileActivityService>();
        var sessionId = new MongoId();
        service.AddActiveProfile(sessionId, 0);

        Assert.That(service.IsInRaid(sessionId), Is.False);

        service.SetInRaid(sessionId, true);
        Assert.That(service.IsInRaid(sessionId), Is.True);

        service.SetInRaid(sessionId, false);
        Assert.That(service.IsInRaid(sessionId), Is.False);
    }
}
