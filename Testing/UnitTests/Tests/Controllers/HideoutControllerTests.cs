using NUnit.Framework;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Cloners;

namespace UnitTests.Tests.Controllers;

[TestFixture]
public class HideoutControllerTests
{
    private const int WallStageTwoSeconds = 43200;
    private const int WallStageThreeSeconds = 86400;

    private HideoutController _controller = null!;
    private TimeUtil _timeUtil = null!;
    private PmcData _pmc = null!;

    [SetUp]
    public void SetUp()
    {
        var di = DI.GetInstance();
        _controller = di.GetService<HideoutController>();
        _timeUtil = di.GetService<TimeUtil>();
        var template = di.GetService<ProfileHelper>().GetProfileTemplateForSide("Standard", "Usec");
        _pmc = di.GetService<ICloner>().Clone(template)!.Character!;
        Area(HideoutAreas.MedStation).Level = 0;
        Area(HideoutAreas.WaterCollector).Level = 0;
        Area(HideoutAreas.EmergencyWall).Level = 0;
    }

    [Test]
    public void UpgradeComplete_WaterCollectorAfterMedstation_StartsWallStageTwo()
    {
        Area(HideoutAreas.MedStation).Level = 1;

        Complete(HideoutAreas.WaterCollector);

        AssertWall(level: 1, constructing: true, WallStageTwoSeconds);
    }

    [Test]
    public void UpgradeComplete_WaterCollectorWithoutMedstation_LeavesWallClosed()
    {
        Complete(HideoutAreas.WaterCollector);

        AssertWall(level: 0, constructing: false, 0);
    }

    [Test]
    public void UpgradeComplete_WallStageTwo_StartsStageThree()
    {
        Area(HideoutAreas.EmergencyWall).Level = 1;

        Complete(HideoutAreas.EmergencyWall);

        AssertWall(level: 2, constructing: true, WallStageThreeSeconds);
    }

    [Test]
    public void UpgradeComplete_WallStageThree_WaitsForTheSledgehammer()
    {
        Area(HideoutAreas.EmergencyWall).Level = 2;

        Complete(HideoutAreas.EmergencyWall);

        AssertWall(level: 3, constructing: false, 0);
    }

    [TestCase(5, 1, 5)]
    [TestCase(-10, 2, 14)]
    [TestCase(-30, 3, 0)]
    public void FinishAutoUpgrades_WallBuiltWhileAway_CountsFromTheEndOfEachStage(int stageTwoHoursLeft, int level, int hoursLeft)
    {
        var wall = Area(HideoutAreas.EmergencyWall);
        wall.Level = 1;
        wall.Constructing = true;
        wall.CompleteTime = (int)_timeUtil.GetTimeStamp() + stageTwoHoursLeft * 3600;
        var bonuses = _pmc.Bonuses!.Count;

        DI.GetInstance().GetService<HideoutHelper>().FinishAutoUpgrades(_pmc);

        AssertWall(level, constructing: hoursLeft > 0, hoursLeft * 3600);
        Assert.That(_pmc.Bonuses.Count > bonuses, Is.EqualTo(level > 1));
    }

    [TestCase(3, false)]
    [TestCase(3, true)]
    [TestCase(5, true)]
    public void FinishAutoUpgrades_WallPastStageThree_WaitsForThePlayer(int level, bool constructing)
    {
        var wall = Area(HideoutAreas.EmergencyWall);
        wall.Level = level;
        wall.Constructing = constructing;
        wall.CompleteTime = constructing ? (int)_timeUtil.GetTimeStamp() : 0;

        DI.GetInstance().GetService<HideoutHelper>().FinishAutoUpgrades(_pmc);

        AssertWall(level, constructing, 0);
    }

    [Test]
    public void UpgradeComplete_ClientReportsWallStageOne_KeepsStageTwoRunning()
    {
        Area(HideoutAreas.MedStation).Level = 1;
        Complete(HideoutAreas.WaterCollector);

        Report(HideoutAreas.EmergencyWall);

        AssertWall(level: 1, constructing: true, WallStageTwoSeconds);
    }

    [Test]
    public void StartAutoUpgrade_SecondGunRack_WaitsForTheFirst()
    {
        var rack = Area(HideoutAreas.WeaponStandSecondary);

        DI.GetInstance().GetService<HideoutHelper>().StartAutoUpgrade(rack, _timeUtil.GetTimeStamp());

        Assert.That(rack.Constructing ?? false, Is.False);
    }

    private void Complete(HideoutAreas areaType)
    {
        var area = Area(areaType);
        area.Constructing = true;
        area.CompleteTime = (int)_timeUtil.GetTimeStamp();

        Report(areaType);
    }

    private void Report(HideoutAreas areaType)
    {
        _controller.UpgradeComplete(
            _pmc,
            new HideoutUpgradeCompleteRequestData { AreaType = areaType },
            new MongoId(),
            new ItemEventRouterResponse { Warnings = [] }
        );
    }

    private void AssertWall(int level, bool constructing, int secondsLeft)
    {
        var wall = Area(HideoutAreas.EmergencyWall);
        var completeTime = constructing ? _timeUtil.GetTimeStamp() + secondsLeft : 0;
        Assert.Multiple(() =>
        {
            Assert.That(wall.Level, Is.EqualTo(level));
            Assert.That(wall.Constructing ?? false, Is.EqualTo(constructing));
            Assert.That(wall.CompleteTime ?? 0, Is.EqualTo(completeTime).Within(2));
        });
    }

    private BotHideoutArea Area(HideoutAreas areaType)
    {
        foreach (var area in _pmc.Hideout!.Areas!)
        {
            if (area.Type == areaType)
            {
                return area;
            }
        }

        throw new InvalidOperationException($"Profile template has no {areaType} area");
    }
}
