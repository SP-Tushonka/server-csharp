using NUnit.Framework;
using SPTarkov.Server.Core.Generators.Loot;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Server;
using SPTarkov.Server.Core.Utils.Cloners;

namespace UnitTests.Tests.Generators;

[TestFixture]
public class LocationLootGeneratorTests
{
    // Shoreline's quest hard drive has one template id and thirteen captured positions
    private const string HardDrive = "item_barter_electr_hdd_NosQuests_quest";

    private LocationLootGenerator _generator = default!;
    private LocationTable _locations = default!;
    private ICloner _cloner = default!;

    [SetUp]
    public void Setup()
    {
        _generator = DI.GetInstance().GetService<LocationLootGenerator>();
        _locations = DI.GetInstance().GetService<LocationTable>();
        _cloner = DI.GetInstance().GetService<ICloner>();
    }

    [Test]
    public void GenerateDynamicLoot_ForcedQuestItem_OnePerRaidAtVaryingPositions()
    {
        var shoreline = _locations.GetLocation("shoreline")!;
        var positions = new HashSet<string>();

        for (var raid = 0; raid < 40; raid++)
        {
            var loot = _generator.GenerateDynamicLoot(
                _cloner.Clone(shoreline.LooseLoot!.Value)!,
                _cloner.Clone(shoreline.StaticAmmo)!,
                "shoreline"
            );
            var drives = loot.Where(point => point.Id!.StartsWith(HardDrive)).ToList();
            Assert.That(drives, Has.Count.EqualTo(1), "one hard drive per raid");
            var position = drives[0].Position;
            positions.Add($"{position.X},{position.Y},{position.Z}");
        }

        Assert.That(positions.Count, Is.GreaterThan(1), "the hard drive should move between raids");
    }

    [Test]
    public void GenerateDynamicLoot_ScourgeEventActive_SpawnsOneSuitcaseOnLabs()
    {
        DI.GetInstance().GetService<SeasonalEventService>().ForceSeasonalEvent(SeasonalEventType.Scourge);
        var labs = _locations.GetLocation("laboratory")!;
        var positions = new HashSet<string>();

        for (var raid = 0; raid < 20; raid++)
        {
            var loot = _generator.GenerateDynamicLoot(_cloner.Clone(labs.LooseLoot!.Value)!, _cloner.Clone(labs.StaticAmmo)!, "laboratory");
            var suitcases = loot.Where(point => point.Id!.StartsWith("item_container_event_scourge_suitcase")).ToList();
            Assert.That(suitcases, Has.Count.EqualTo(1));
            positions.Add($"{suitcases[0].Position.X},{suitcases[0].Position.Z}");
        }

        Assert.That(positions, Has.Count.EqualTo(2), "the suitcase alternates between its two spots");
    }

    [TestCase("bigmap")]
    [TestCase("factory4_day")]
    [TestCase("factory4_night")]
    [TestCase("factory_event")]
    [TestCase("icebreaker")]
    [TestCase("interchange")]
    [TestCase("laboratory")]
    [TestCase("laboratory_dark")]
    [TestCase("laboratory_event")]
    [TestCase("labyrinth")]
    [TestCase("lighthouse")]
    [TestCase("rezervbase")]
    [TestCase("sandbox")]
    [TestCase("sandbox_high")]
    [TestCase("sandbox_start")]
    [TestCase("shoreline")]
    [TestCase("tarkovstreets")]
    [TestCase("terminal")]
    [TestCase("woods")]
    public void GenerateDynamicLoot_EveryMap_SpawnsTheLiveAmountAndAllForcedLoot(string locationId)
    {
        var looseLoot = _locations.GetLocation(locationId)!.LooseLoot!.Value!;
        var live = looseLoot.SpawnpointCount!.Mean;
        var forced = looseLoot
            .SpawnpointsForced!.Concat(looseLoot.Spawnpoints!.Where(point => point.Probability == 1))
            .Select(point => point.Template!.Id)
            .Where(id => !id.Contains("scourge", StringComparison.OrdinalIgnoreCase))
            .ToHashSet();

        foreach (
            var loot in GenerateRaids(
                locationId,
                looseLoot with
                {
                    SpawnpointCount = new SpawnpointCount { Mean = live, Std = 0 },
                },
                2
            )
        )
        {
            Assert.Multiple(() =>
            {
                Assert.That(loot, Has.Count.EqualTo(live).Within(3).Percent);
                Assert.That(forced.Except(loot.Select(point => point.Id)), Is.Empty);
            });
        }
    }

    [Test]
    public void GenerateDynamicLoot_Customs_SpawnsHalfOfTheDocuments()
    {
        var looseLoot = _locations.GetLocation("bigmap")!.LooseLoot!.Value!;
        var documents = looseLoot.Spawnpoints!.Where(point => point.Template!.Id.StartsWith("Barter_Info")).ToList();
        var average = GenerateRaids("bigmap", looseLoot with { Spawnpoints = documents }, 60)
            .Average(loot => loot.Count(point => point.Id.StartsWith("Barter_Info")));

        Assert.That(documents, Has.Count.EqualTo(30));
        Assert.That(average, Is.EqualTo(14).Within(2));
    }

    [Test]
    public void GenerateDynamicLoot_TerminalWeaponSpot_AlwaysFilledWithVaryingWeapons()
    {
        var weapons = new HashSet<MongoId>();

        foreach (var loot in GenerateRaids("terminal", _locations.GetLocation("terminal")!.LooseLoot!.Value!, 20))
        {
            var spot = loot.Where(point => point.Id == "weapon (3) [8a8a54fc-7df1-4b25-8ebb-59da7d59aac7]").ToList();
            Assert.That(spot, Has.Count.EqualTo(1));
            weapons.Add(spot[0].Items!.First().Template);
        }

        Assert.That(weapons, Has.Count.GreaterThan(2));
    }

    [Test]
    public void Statics_EveryRandomisedContainer_HasAGroup()
    {
        var missing = new List<string>();
        foreach (
            var locationId in new[]
            {
                "bigmap",
                "factory4_day",
                "factory4_night",
                "interchange",
                "laboratory",
                "labyrinth",
                "lighthouse",
                "rezervbase",
                "sandbox",
                "sandbox_high",
                "shoreline",
                "tarkovstreets",
                "woods",
                "factory_event",
                "laboratory_event",
            }
        )
        {
            var location = _locations.GetLocation(locationId)!;
            var groups = location.Statics!.Containers!;
            missing.AddRange(
                location
                    .StaticContainers!.Value!.StaticContainers!.Where(container =>
                        container.Probability < 1 && !container.Template!.IsAlwaysSpawn
                    )
                    .Where(container => !groups.ContainsKey(container.Template!.Id!))
                    .Select(container => $"{locationId}/{container.Template!.Id}")
            );
        }

        Assert.That(missing, Is.Empty);
    }

    [TestCase("factory_event", "factory4_day", 1.0)]
    [TestCase("laboratory_event", "laboratory", 0.05)]
    public void LooseLoot_EventMaps_HaveTheirOwnPositions(string eventMap, string baseMap, double minimumOwnShare)
    {
        // Both event maps shipped as a copy of the base map's loot, which put every factory_event
        // item at a position that map does not have
        var eventPositions = LoosePositions(eventMap);
        var basePositions = LoosePositions(baseMap);
        var ownShare = (double)eventPositions.Except(basePositions).Count() / eventPositions.Count;

        Assert.That(ownShare, Is.GreaterThanOrEqualTo(minimumOwnShare), $"{eventMap} positions not found on {baseMap}");
    }

    [TestCase("factory_event")]
    [TestCase("laboratory_event")]
    public void GenerateStaticContainers_EventMaps_ProduceLoot(string locationId)
    {
        var containers = _generator.GenerateStaticContainers(locationId, _cloner.Clone(_locations.GetLocation(locationId)!.StaticAmmo)!);

        Assert.That(containers, Is.Not.Empty);
        Assert.That(containers.Sum(container => container.Items!.Count()), Is.GreaterThan(0));
    }

    [Test]
    public void GenerateStaticContainers_RandomisedGroups_SpawnEachContainerOnce()
    {
        var woods = _locations.GetLocation("woods")!;

        for (var raid = 0; raid < 20; raid++)
        {
            var containers = _generator.GenerateStaticContainers("woods", _cloner.Clone(woods.StaticAmmo)!);
            var repeated = containers
                .Where(container => container.IsContainer == true)
                .GroupBy(container => container.Id)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key);

            Assert.That(repeated, Is.Empty);
        }
    }

    private List<List<SpawnpointTemplate>> GenerateRaids(string locationId, LooseLoot looseLoot, int count)
    {
        var staticAmmo = _locations.GetLocation(locationId)!.StaticAmmo;
        var raids = new List<List<SpawnpointTemplate>>();
        for (var raid = 0; raid < count; raid++)
        {
            raids.Add(_generator.GenerateDynamicLoot(_cloner.Clone(looseLoot)!, _cloner.Clone(staticAmmo)!, locationId));
        }

        return raids;
    }

    private HashSet<(double, double, double)> LoosePositions(string locationId)
    {
        var looseLoot = _locations.GetLocation(locationId)!.LooseLoot!.Value!;

        return looseLoot
            .Spawnpoints!.Concat(looseLoot.SpawnpointsForced!)
            .Select(point =>
                (
                    Math.Round(point.Template!.Position!.X, 2),
                    Math.Round(point.Template.Position.Y, 2),
                    Math.Round(point.Template.Position.Z, 2)
                )
            )
            .ToHashSet();
    }
}
