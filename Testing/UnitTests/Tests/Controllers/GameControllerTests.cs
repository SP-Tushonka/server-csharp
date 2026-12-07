using NUnit.Framework;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;

namespace UnitTests.Tests.Controllers;

[TestFixture]
public class GameControllerTests
{
    private GameController _controller = default!;
    private SeasonTable _seasonTable = default!;
    private TimeUtil _timeUtil = default!;

    [SetUp]
    public void Setup()
    {
        _controller = DI.GetInstance().GetService<GameController>();
        _seasonTable = DI.GetInstance().GetService<SeasonTable>();
        _timeUtil = DI.GetInstance().GetService<TimeUtil>();
    }

    [TestCase(-10, 355)]
    [TestCase(20, 385)]
    [TestCase(60, 60)]
    public void GetActiveSeason_EndsWithinThirtyDays_ExtendsByAYear(int endsInDays, int expectedDays)
    {
        var season = _seasonTable.Active.Season!;
        var stored = season.EndTs;
        var seasonEnd = _timeUtil.GetTimeStampFromNowDays(endsInDays);
        season.EndTs = seasonEnd;
        try
        {
            var endTs = _controller.GetActiveSeason().Season!.EndTs;

            Assert.That(endTs, Is.EqualTo(seasonEnd + (expectedDays - endsInDays) * 86400L));
            Assert.That(season.EndTs, Is.EqualTo(seasonEnd));
        }
        finally
        {
            season.EndTs = stored;
        }
    }
}
