using NUnit.Framework;
using SPTarkov.Server.Web.Utils;

namespace UnitTests.Tests.Utils;

[TestFixture]
public class ConfigJsonLabelsTests
{
    [TestCase("botRolesWithDogTags", "Bot roles with dog tags")]
    [TestCase("BTRSettings", "BTR settings")]
    [TestCase("isPMC", "Is PMC")]
    [TestCase("followerBoarClose1", "Follower boar close 1")]
    [TestCase("max_level", "Max level")]
    [TestCase("kind", "Kind")]
    [TestCase("5449016a4bdc2d6f028b456f", "5449016a4bdc2d6f028b456f")]
    [TestCase("[3]", "[3]")]
    [TestCase("12", "12")]
    public void Humanize_ProducesReadableLabels(string key, string expected)
    {
        Assert.That(ConfigJsonLabels.Humanize(key), Is.EqualTo(expected));
    }
}
