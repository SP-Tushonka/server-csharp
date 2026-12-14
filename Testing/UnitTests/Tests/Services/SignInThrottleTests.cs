using NUnit.Framework;
using SPTarkov.Server.Web.Services;

namespace UnitTests.Tests.Services;

[TestFixture]
public class SignInThrottleTests
{
    private const string Address = "203.0.113.5";

    private TestClock _clock;
    private SignInThrottle _throttle;

    [SetUp]
    public void SetUp()
    {
        _clock = new TestClock();
        _throttle = new SignInThrottle(_clock);
    }

    [Test]
    public void FirstFiveTriesAreFree()
    {
        for (var i = 0; i < 5; i++)
        {
            Assert.That(_throttle.Begin(Address), Is.EqualTo(TimeSpan.Zero));
        }

        Assert.That(_throttle.Begin(Address), Is.GreaterThan(TimeSpan.Zero));
    }

    [Test]
    public void WaitGrowsUpToThirtySeconds()
    {
        List<double> waits = [];
        for (var i = 0; i < 12; i++)
        {
            _throttle.Begin(Address);
            var wait = _throttle.Begin(Address);
            if (wait > TimeSpan.Zero)
            {
                waits.Add(wait.TotalSeconds);
                _clock.Now += wait;
            }
        }

        Assert.That(waits, Is.Ordered);
        Assert.That(waits[0], Is.EqualTo(1));
        Assert.That(waits[^1], Is.EqualTo(30));
    }

    [Test]
    public void RightPasswordClearsTheTries()
    {
        for (var i = 0; i < 5; i++)
        {
            _throttle.Begin(Address);
        }

        _throttle.Clear(Address);

        Assert.That(_throttle.Begin(Address), Is.EqualTo(TimeSpan.Zero));
    }

    [Test]
    public void OtherAddressesAreNotSlowedDown()
    {
        for (var i = 0; i < 6; i++)
        {
            _throttle.Begin(Address);
        }

        Assert.That(_throttle.Begin("203.0.113.6"), Is.EqualTo(TimeSpan.Zero));
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch.AddDays(1);

        public override DateTimeOffset GetUtcNow()
        {
            return Now;
        }
    }
}
