using NUnit.Framework;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Services;
using SPTarkov.Server.Core.Services.InRaid;

namespace UnitTests.Tests.Services;

[TestFixture]
public class LocationLifecycleServiceTests
{
    private LocationLifecycleService _locationLifecycle;

    [OneTimeSetUp]
    public void Initialize()
    {
        _locationLifecycle = DI.GetInstance().GetService<LocationLifecycleService>();
    }

    [Test]
    public void IsSide_ReturnsTrue_ForPmc_DefaultCheck_IsCaseInsensitive()
    {
        // Default side is "pmc"; ensure case-insensitive match works
        Assert.IsTrue(_locationLifecycle.IsSide("PMC", "pmc"));
        Assert.IsTrue(_locationLifecycle.IsSide("pmc", "pmc"));
    }

    [Test]
    public void IsSide_ReturnsFalse_ForNonMatchingSide()
    {
        Assert.IsFalse(_locationLifecycle.IsSide("savage", "pmc"));
        Assert.IsFalse(_locationLifecycle.IsSide("beAr", "pmc"));
    }

    [Test]
    public void IsSide_ReturnsTrue_WhenCheckingScavAgainstSavage_IsCaseInsensitive()
    {
        // In code, scav side string used for extracts is "savage"
        Assert.IsTrue(_locationLifecycle.IsSide("SAVAGE", "savage"));
        Assert.IsTrue(_locationLifecycle.IsSide("savage", "savage"));
    }

    [Test]
    public void ProcessPostRaidQuests_ClientSendsQuestTwice_KeepsTheFirstRecord()
    {
        var daily = new MongoId();
        var other = CreateQuest(new MongoId(), QuestStatusEnum.Started);
        var first = CreateQuest(daily, QuestStatusEnum.Success);

        var quests = _locationLifecycle.ProcessPostRaidQuests([first, other, CreateQuest(daily, QuestStatusEnum.Started)]);

        Assert.That(quests, Has.Count.EqualTo(2));
        Assert.That(quests[0], Is.SameAs(first));
        Assert.That(quests[1], Is.SameAs(other));
    }

    [TestCase(false)]
    [TestCase(null)]
    public void IsTransmitterWiped_ReturnsTrue_WhenEncodingIsLost(bool? isEncodedAfterRaid)
    {
        var id = new MongoId();

        Assert.IsTrue(_locationLifecycle.IsTransmitterWiped([CreateTransmitter(id, true)], [CreateTransmitter(id, isEncodedAfterRaid)]));
    }

    [Test]
    public void IsTransmitterWiped_ReturnsFalse_WhenStillEncoded()
    {
        var id = new MongoId();

        Assert.IsFalse(_locationLifecycle.IsTransmitterWiped([CreateTransmitter(id, true)], [CreateTransmitter(id, true)]));
    }

    [Test]
    public void IsTransmitterWiped_ReturnsFalse_WhenMissingAfterRaid()
    {
        var otherTransmitter = CreateTransmitter(new MongoId(), false);

        Assert.IsFalse(_locationLifecycle.IsTransmitterWiped([CreateTransmitter(new MongoId(), true)], [otherTransmitter]));
    }

    [Test]
    public void IsTransmitterWiped_ReturnsFalse_WhenNeverEncoded()
    {
        var id = new MongoId();

        Assert.IsFalse(_locationLifecycle.IsTransmitterWiped([CreateTransmitter(id, false)], [CreateTransmitter(id, false)]));
    }

    private static QuestStatus CreateQuest(MongoId questId, QuestStatusEnum status)
    {
        return new QuestStatus
        {
            QId = questId,
            StartTime = 1,
            Status = status,
            StatusTimers = new Dictionary<QuestStatusEnum, double> { { status, 1 } },
        };
    }

    private static Item CreateTransmitter(MongoId id, bool? isEncoded)
    {
        return new Item
        {
            Id = id,
            Template = ItemTpl.RADIOTRANSMITTER_DIGITAL_SECURE_DSP_RADIO_TRANSMITTER,
            Upd = isEncoded is null ? null : new Upd { RecodableComponent = new UpdRecodableComponent { IsEncoded = isEncoded } },
        };
    }
}
