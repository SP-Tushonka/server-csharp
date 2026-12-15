using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using SPTarkov.Server.Core.Loaders;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Web.Models.Configs;
using SPTarkov.Server.Web.Services;
using UnitTests.Mock;

namespace UnitTests.Tests.Services;

[TestFixture]
[NonParallelizable]
public class ConfigEditorPresetTests
{
    private static readonly string _presetDirectory = Path.Combine("user", "config-presets");
    private const string LegacyPresetId = "6710000000000000000000aa";

    private JsonUtil _jsonUtil = null!;
    private HideoutConfig _diskHideoutConfig = null!;
    private HideoutConfig _runtimeHideoutConfig = null!;
    private IServiceProvider _services = null!;
    private ConfigEditorService _service = null!;

    [SetUp]
    public async Task SetUp()
    {
        DeletePresetDirectory();

        _jsonUtil = DI.GetInstance().GetService<JsonUtil>();
        _diskHideoutConfig = (HideoutConfig)(await ConfigLoader.Initialize(applyPresets: false))[typeof(HideoutConfig)];

        // Changing the configs in the shared DI container would affect other tests
        var runtimeConfigs = await ConfigLoader.Initialize(applyPresets: false);
        _runtimeHideoutConfig = (HideoutConfig)runtimeConfigs[typeof(HideoutConfig)];

        var services = new ServiceCollection();
        foreach (var (type, config) in runtimeConfigs)
        {
            services.AddSingleton(type, config);
        }

        _services = services.BuildServiceProvider();
        _service = new ConfigEditorService(_services, _jsonUtil, [], new MockLogger<ConfigEditorService>());
    }

    [TearDown]
    public void TearDown()
    {
        DeletePresetDirectory();
    }

    [Test]
    public async Task LegacySnapshot_MigratesToPatchOfChangedValues()
    {
        WriteLegacyPreset(overrideCraftTimeSeconds: 60);

        await _service.EnsurePresetsLoadedAsync();

        var preset = _service.GetPresets().Single();
        Assert.That(preset.Id, Is.EqualTo(LegacyPresetId));
        Assert.That(preset.Configs.Keys, Is.EquivalentTo(new[] { "HIDEOUT" }));
        Assert.That(JsonNode.DeepEquals(preset.Configs["HIDEOUT"], JsonNode.Parse("""{"overrideCraftTimeSeconds":60}""")), Is.True);
        Assert.That(_service.IsPresetActive(preset.Id), Is.False);
        Assert.That(
            preset.Baselines["HIDEOUT"]["overrideCraftTimeSeconds"]!.GetValue<int>(),
            Is.EqualTo(_diskHideoutConfig.OverrideCraftTimeSeconds)
        );
        Assert.That(_service.GetPresetDrift(preset.Id), Is.Empty);
        Assert.That(File.Exists(Path.Combine(_presetDirectory, "legacy", $"{LegacyPresetId}.json")), Is.True);
        Assert.That(ConfigPresetStore.Read(Path.Combine(_presetDirectory, $"{LegacyPresetId}.json"))?.Configs.Count, Is.EqualTo(1));
    }

    [Test]
    public async Task ActivatingPreset_AppliesToRuntimeAndStartupAndDeactivatingRestores()
    {
        WriteLegacyPreset(overrideCraftTimeSeconds: 60);
        await _service.EnsurePresetsLoadedAsync();
        var presetId = _service.GetPresets().Single().Id;

        await _service.SetPresetActiveAsync(presetId, true);

        Assert.That(_runtimeHideoutConfig.OverrideCraftTimeSeconds, Is.EqualTo(60));
        var startupConfig = (HideoutConfig)(await ConfigLoader.Initialize(applyPresets: true))[typeof(HideoutConfig)];
        Assert.That(startupConfig.OverrideCraftTimeSeconds, Is.EqualTo(60));

        await _service.SetPresetActiveAsync(presetId, false);

        Assert.That(_runtimeHideoutConfig.OverrideCraftTimeSeconds, Is.EqualTo(_diskHideoutConfig.OverrideCraftTimeSeconds));
        startupConfig = (HideoutConfig)(await ConfigLoader.Initialize(applyPresets: true))[typeof(HideoutConfig)];
        Assert.That(startupConfig.OverrideCraftTimeSeconds, Is.EqualTo(_diskHideoutConfig.OverrideCraftTimeSeconds));
    }

    [Test]
    public async Task SavePreset_StoresOnlyTheEditedValues()
    {
        await _service.EnsurePresetsLoadedAsync();
        var origin = SerializeRuntimeHideout();
        var edited = JsonNode.Parse(origin)!.AsObject();
        edited["overrideBuildTimeSeconds"] = 30;

        var preset = await _service.SavePresetAsync("HIDEOUT", "Fast builds", origin, edited.ToJsonString());

        Assert.That(preset.Configs.Keys, Is.EquivalentTo(new[] { "HIDEOUT" }));
        Assert.That(JsonNode.DeepEquals(preset.Configs["HIDEOUT"], JsonNode.Parse("""{"overrideBuildTimeSeconds":30}""")), Is.True);
        Assert.That(_runtimeHideoutConfig.OverrideBuildTimeSeconds, Is.EqualTo(_diskHideoutConfig.OverrideBuildTimeSeconds));
    }

    [Test]
    public async Task SavePreset_LeavesOutRuntimeOnlyValues()
    {
        await _service.EnsurePresetsLoadedAsync();

        _runtimeHideoutConfig.HoursForSkillCrafting += 7;
        var origin = SerializeRuntimeHideout();
        var edited = JsonNode.Parse(origin)!.AsObject();
        edited["overrideBuildTimeSeconds"] = 30;

        var preset = await _service.SavePresetAsync("HIDEOUT", "Fast builds", origin, edited.ToJsonString());

        Assert.That(JsonNode.DeepEquals(preset.Configs["HIDEOUT"], JsonNode.Parse("""{"overrideBuildTimeSeconds":30}""")), Is.True);
    }

    [Test]
    public async Task SavePreset_AirdropWeightStoresOnlyThatWeight()
    {
        await _service.EnsurePresetsLoadedAsync();
        var airdropConfig = (await ConfigLoader.Initialize(applyPresets: false))[typeof(AirdropConfig)];
        var origin = _jsonUtil.Serialize(airdropConfig, typeof(AirdropConfig))!;
        var edited = JsonNode.Parse(origin)!.AsObject();

        // Enum keys are written as numbers
        edited["airdropTypeWeightings"]!["1"] = 250;

        var preset = await _service.SavePresetAsync("AIRDROP", "Barter drops", origin, edited.ToJsonString());

        Assert.That(
            JsonNode.DeepEquals(preset.Configs["AIRDROP"], JsonNode.Parse("""{"airdropTypeWeightings":{"1":250}}""")),
            Is.True,
            preset.Configs["AIRDROP"].ToJsonString()
        );
    }

    [Test]
    public async Task SavePreset_EditingAValueBackRemovesItFromThePreset()
    {
        await _service.EnsurePresetsLoadedAsync();
        var origin = SerializeRuntimeHideout();
        var edited = JsonNode.Parse(origin)!.AsObject();
        edited["overrideBuildTimeSeconds"] = 30;
        edited["overrideCraftTimeSeconds"] = 60;
        await _service.SavePresetAsync("HIDEOUT", "Fast", origin, edited.ToJsonString());

        var reverted = edited.DeepClone().AsObject();
        reverted["overrideBuildTimeSeconds"] = _diskHideoutConfig.OverrideBuildTimeSeconds;
        var preset = await _service.SavePresetAsync("HIDEOUT", "Fast", edited.ToJsonString(), reverted.ToJsonString());

        Assert.That(JsonNode.DeepEquals(preset.Configs["HIDEOUT"], JsonNode.Parse("""{"overrideCraftTimeSeconds":60}""")), Is.True);
    }

    [Test]
    public async Task SavePreset_WithoutEditsIsRejectedForNewPresets()
    {
        await _service.EnsurePresetsLoadedAsync();
        var origin = SerializeRuntimeHideout();

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.SavePresetAsync("HIDEOUT", "Empty", origin, origin));
        Assert.That(_service.GetPresets(), Is.Empty);
    }

    [Test]
    public async Task ChangedDefault_IsReportedAsDrift()
    {
        await _service.EnsurePresetsLoadedAsync();
        var origin = SerializeRuntimeHideout();
        var edited = JsonNode.Parse(origin)!.AsObject();
        edited["overrideBuildTimeSeconds"] = 30;
        var preset = await _service.SavePresetAsync("HIDEOUT", "Fast builds", origin, edited.ToJsonString());
        Assert.That(_service.GetPresetDrift(preset.Id), Is.Empty);

        var baselines = new Dictionary<string, JsonObject>(preset.Baselines)
        {
            ["HIDEOUT"] = new JsonObject { ["overrideBuildTimeSeconds"] = 12345 },
        };
        ConfigPresetStore.Write(preset with { Baselines = baselines });

        var reloadedService = new ConfigEditorService(
            new ServiceCollection().BuildServiceProvider(),
            _jsonUtil,
            [],
            new MockLogger<ConfigEditorService>()
        );
        await reloadedService.EnsurePresetsLoadedAsync();

        var drift = reloadedService.GetPresetDrift(preset.Id, "HIDEOUT").Single();
        Assert.That(drift.Path, Is.EqualTo("/overrideBuildTimeSeconds"));
        Assert.That(drift.Baseline!.GetValue<int>(), Is.EqualTo(12345));
        Assert.That(drift.Current!.GetValue<int>(), Is.EqualTo(_diskHideoutConfig.OverrideBuildTimeSeconds));
    }

    [Test]
    public async Task MovingActivePreset_ChangesWhichValueWins()
    {
        await _service.EnsurePresetsLoadedAsync();
        var slow = await SaveHideoutPreset("Slow", "overrideCraftTimeSeconds", 90);
        var fast = await SaveHideoutPreset("Fast", "overrideCraftTimeSeconds", 60);
        await _service.SetPresetActiveAsync(slow.Id, true);
        await _service.SetPresetActiveAsync(fast.Id, true);
        Assert.That(_runtimeHideoutConfig.OverrideCraftTimeSeconds, Is.EqualTo(60));

        await _service.MoveActivePresetAsync(fast.Id, -1);

        Assert.That(_service.GetActivePresetIds(), Is.EqualTo(new[] { fast.Id, slow.Id }));
        Assert.That(_runtimeHideoutConfig.OverrideCraftTimeSeconds, Is.EqualTo(90));
    }

    [Test]
    public async Task RenamingToAnExistingName_IsRejected()
    {
        await _service.EnsurePresetsLoadedAsync();
        var first = await SaveHideoutPreset("First", "overrideCraftTimeSeconds", 60);
        await SaveHideoutPreset("Second", "overrideBuildTimeSeconds", 30);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.RenamePresetAsync(first.Id, "second"));
        Assert.That((await _service.RenamePresetAsync(first.Id, "Renamed")).Name, Is.EqualTo("Renamed"));
    }

    [Test]
    public async Task DuplicatingPreset_CopiesChangesAsInactive()
    {
        await _service.EnsurePresetsLoadedAsync();
        var original = await SaveHideoutPreset("Fast", "overrideCraftTimeSeconds", 60);
        await _service.SetPresetActiveAsync(original.Id, true);

        var copy = await _service.DuplicatePresetAsync(original.Id);

        Assert.That(copy.Id, Is.Not.EqualTo(original.Id));
        Assert.That(copy.Name, Is.EqualTo("Fast copy"));
        Assert.That(JsonNode.DeepEquals(copy.Configs["HIDEOUT"], original.Configs["HIDEOUT"]), Is.True);
        Assert.That(_service.IsPresetActive(copy.Id), Is.False);
    }

    [Test]
    public async Task RemovingKeyFromActivePreset_RestoresOnlyThatKey()
    {
        await _service.EnsurePresetsLoadedAsync();
        var origin = SerializeRuntimeHideout();
        var edited = JsonNode.Parse(origin)!.AsObject();
        edited["overrideCraftTimeSeconds"] = 60;
        edited["overrideBuildTimeSeconds"] = 30;
        var preset = await _service.SavePresetAsync("HIDEOUT", "Fast", origin, edited.ToJsonString());
        await _service.SetPresetActiveAsync(preset.Id, true);

        await _service.RemovePresetKeyAsync(preset.Id, "HIDEOUT", ["overrideBuildTimeSeconds"]);

        Assert.That(_runtimeHideoutConfig.OverrideBuildTimeSeconds, Is.EqualTo(_diskHideoutConfig.OverrideBuildTimeSeconds));
        Assert.That(_runtimeHideoutConfig.OverrideCraftTimeSeconds, Is.EqualTo(60));
        Assert.That(
            JsonNode.DeepEquals(_service.GetPreset(preset.Id)!.Configs["HIDEOUT"], JsonNode.Parse("""{"overrideCraftTimeSeconds":60}""")),
            Is.True
        );
    }

    [Test]
    public async Task ExportedPreset_ImportsAsInactiveCopy()
    {
        await _service.EnsurePresetsLoadedAsync();
        var original = await SaveHideoutPreset("Fast", "overrideCraftTimeSeconds", 60);

        var imported = await _service.ImportPresetAsync(_service.ExportPreset(original.Id));

        Assert.That(imported.Id, Is.Not.EqualTo(original.Id));
        Assert.That(imported.Name, Is.EqualTo("Fast 2"));
        Assert.That(JsonNode.DeepEquals(imported.Configs["HIDEOUT"], original.Configs["HIDEOUT"]), Is.True);
        Assert.That(_service.IsPresetActive(imported.Id), Is.False);
    }

    [Test]
    public async Task ImportingLegacySnapshot_MigratesIt()
    {
        await _service.EnsurePresetsLoadedAsync();
        WriteLegacyPreset(overrideCraftTimeSeconds: 60);
        var legacyPath = Path.Combine(_presetDirectory, $"{LegacyPresetId}.json");
        var legacyJson = await File.ReadAllTextAsync(legacyPath);
        File.Delete(legacyPath);

        var imported = await _service.ImportPresetAsync(legacyJson);

        Assert.That(JsonNode.DeepEquals(imported.Configs["HIDEOUT"], JsonNode.Parse("""{"overrideCraftTimeSeconds":60}""")), Is.True);
    }

    [Test]
    public async Task PresetEntries_ListEachKeyWithItsDefault()
    {
        await _service.EnsurePresetsLoadedAsync();
        var preset = await SaveHideoutPreset("Fast", "overrideCraftTimeSeconds", 60);

        var entry = (await _service.GetPresetEntriesAsync(preset.Id)).Single();

        Assert.That(entry.ConfigId, Is.EqualTo("HIDEOUT"));
        Assert.That(entry.DisplayPath, Is.EqualTo("/overrideCraftTimeSeconds"));
        Assert.That(entry.Value!.GetValue<int>(), Is.EqualTo(60));
        Assert.That(entry.PreviousValue!.GetValue<int>(), Is.EqualTo(_diskHideoutConfig.OverrideCraftTimeSeconds));
    }

    [Test]
    public async Task CreatedPreset_StartsEmptyAndFillsFromTheEditor()
    {
        await _service.EnsurePresetsLoadedAsync();
        var preset = await _service.CreatePresetAsync("Fast");
        var view = await _service.GetPresetEditViewAsync(preset.Id, "HIDEOUT");
        var edited = JsonNode.Parse(view.PreviewJson)!.AsObject();
        edited["overrideCraftTimeSeconds"] = 60;

        var saved = await _service.SavePresetAsync("HIDEOUT", "Fast", view.PreviewJson, edited.ToJsonString());

        Assert.That(view.Patch, Is.Empty);
        Assert.That(_service.IsPresetActive(preset.Id), Is.False);
        Assert.That(saved.Id, Is.EqualTo(preset.Id));
        Assert.That(JsonNode.DeepEquals(saved.Configs["HIDEOUT"], JsonNode.Parse("""{"overrideCraftTimeSeconds":60}""")), Is.True);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.CreatePresetAsync("fast"));
    }

    [Test]
    public async Task PresetEditView_BaseLeavesOutTheEditedPreset()
    {
        await _service.EnsurePresetsLoadedAsync();
        var slow = await SaveHideoutPreset("Slow", "overrideCraftTimeSeconds", 90);
        var fast = await SaveHideoutPreset("Fast", "overrideCraftTimeSeconds", 60);
        await _service.SetPresetActiveAsync(slow.Id, true);
        await _service.SetPresetActiveAsync(fast.Id, true);

        var view = await _service.GetPresetEditViewAsync(fast.Id, "HIDEOUT");

        Assert.That(JsonNode.Parse(view.BaseJson)!["overrideCraftTimeSeconds"]!.GetValue<int>(), Is.EqualTo(90));
        Assert.That(JsonNode.Parse(view.PreviewJson)!["overrideCraftTimeSeconds"]!.GetValue<int>(), Is.EqualTo(60));
        Assert.That(JsonNode.DeepEquals(view.Patch, JsonNode.Parse("""{"overrideCraftTimeSeconds":60}""")), Is.True);
    }

    [Test]
    public void PendingChanges_ListEditedKeys()
    {
        var origin = SerializeRuntimeHideout();
        var edited = JsonNode.Parse(origin)!.AsObject();
        edited["runIntervalValues"]!["inRaid"] = 99;

        var change = _service.GetPendingChanges("HIDEOUT", origin, edited.ToJsonString()).Single();

        Assert.That(change.Path, Is.EqualTo(new[] { "runIntervalValues", "inRaid" }));
        Assert.That(change.Value!.GetValue<int>(), Is.EqualTo(99));
    }

    [Test]
    public void PendingChanges_ListConfigComparesItemByItem()
    {
        List<SpawnEntry> config = [new("Kaban", true), new("Reshala", true), new("Killa", true)];
        var service = new ConfigEditorService(
            new ServiceCollection().BuildServiceProvider(),
            _jsonUtil,
            [new ListConfigProvider(config)],
            new MockLogger<ConfigEditorService>()
        );
        var origin = _jsonUtil.Serialize(config, typeof(List<SpawnEntry>))!;
        var edited = _jsonUtil.Serialize<List<SpawnEntry>>([config[0], config[1] with { IsBoss = false }])!;

        var changes = service.GetPendingChanges("spawns", origin, edited);

        Assert.That(changes, Has.Count.EqualTo(2));
        Assert.That(changes[0].DisplayPath, Is.EqualTo("/1/IsBoss"));
        Assert.That(changes[0].Value!.GetValue<bool>(), Is.False);
        Assert.That(changes[1].DisplayPath, Is.EqualTo("/2"));
        Assert.That(changes[1].Value, Is.Null);
        Assert.That(changes[1].PreviousValue!["Name"]!.GetValue<string>(), Is.EqualTo("Killa"));
    }

    [Test]
    public async Task TurningPresetOff_BringsBackTheValueAModSet()
    {
        _runtimeHideoutConfig.HoursForSkillCrafting = 4321;
        await _service.EnsurePresetsLoadedAsync();
        var preset = await SaveHideoutPreset("Skills", "hoursForSkillCrafting", 5000);

        await _service.SetPresetActiveAsync(preset.Id, true);
        Assert.That(_runtimeHideoutConfig.HoursForSkillCrafting, Is.EqualTo(5000));

        await _service.SetPresetActiveAsync(preset.Id, false);
        Assert.That(_runtimeHideoutConfig.HoursForSkillCrafting, Is.EqualTo(4321));
    }

    [Test]
    public async Task SavePreset_KeepsTheSptDefaultWhereAModChangedIt()
    {
        _runtimeHideoutConfig.HoursForSkillCrafting = 4321;
        await _service.EnsurePresetsLoadedAsync();
        var sptDefault = _diskHideoutConfig.HoursForSkillCrafting;

        var preset = await SaveHideoutPreset("Skills", "hoursForSkillCrafting", sptDefault);

        Assert.That(preset.Configs["HIDEOUT"]["hoursForSkillCrafting"]!.GetValue<int>(), Is.EqualTo(sptDefault));
    }

    [Test]
    public async Task ModConfig_IsLeftToTheModByDefault()
    {
        var usingPresets = CreateServiceWithMod(new ModConfig { SpawnChance = 10 });
        await usingPresets.EnsurePresetsLoadedAsync();
        var preset = await SaveModPreset(usingPresets, new ModConfig { SpawnChance = 10 }, 75);
        await usingPresets.SetPresetActiveAsync(preset.Id, true);

        var modConfig = new ModConfig { SpawnChance = 10 };
        var service = CreateServiceWithMod(modConfig, usePresets: false);
        service.ApplyPresetsBeforeModsLoad();
        await service.ApplyPresetsAfterModsLoadAsync();

        Assert.That(modConfig.SpawnChance, Is.EqualTo(10));
        Assert.That((await service.GetConfigSummariesAsync()).Single(config => config.Id == "mod").SupportsPresets, Is.False);
        await Assert.ThrowsAsync<InvalidOperationException>(() => SaveModPreset(service, modConfig, 50));
    }

    [Test]
    public async Task ModConfig_FollowsPresetsWhenTheModOptsIn()
    {
        var modConfig = new ModConfig { SpawnChance = 10, Name = "Kaban" };
        var service = CreateServiceWithMod(modConfig);
        await service.EnsurePresetsLoadedAsync();
        var preset = await SaveModPreset(service, modConfig, 75);
        Assert.That(JsonNode.DeepEquals(preset.Configs["mod"], JsonNode.Parse("""{"SpawnChance":75}""")), Is.True);

        await service.SetPresetActiveAsync(preset.Id, true);
        Assert.That(modConfig.SpawnChance, Is.EqualTo(75));
        Assert.That(modConfig.Name, Is.EqualTo("Kaban"));

        await service.SetPresetActiveAsync(preset.Id, false);
        Assert.That(modConfig.SpawnChance, Is.EqualTo(10));
    }

    [Test]
    public async Task Startup_SetsModConfigsAgainAndLeavesServerConfigsToMods()
    {
        var firstRun = CreateServiceWithMod(new ModConfig { SpawnChance = 10 });
        await firstRun.EnsurePresetsLoadedAsync();
        var modPreset = await SaveModPreset(firstRun, new ModConfig { SpawnChance = 10 }, 75);
        var hideoutPreset = await SaveHideoutPreset("Crafts", "overrideCraftTimeSeconds", 60, firstRun);
        await firstRun.SetPresetActiveAsync(modPreset.Id, true);
        await firstRun.SetPresetActiveAsync(hideoutPreset.Id, true);

        var modConfig = new ModConfig { SpawnChance = 10 };
        var restarted = CreateServiceWithMod(modConfig);
        restarted.ApplyPresetsBeforeModsLoad();
        Assert.That(modConfig.SpawnChance, Is.EqualTo(75));

        modConfig.SpawnChance = 20;
        _runtimeHideoutConfig.OverrideCraftTimeSeconds = 30;
        await restarted.ApplyPresetsAfterModsLoadAsync();

        Assert.That(modConfig.SpawnChance, Is.EqualTo(75));
        Assert.That(_runtimeHideoutConfig.OverrideCraftTimeSeconds, Is.EqualTo(30));

        await restarted.SetPresetActiveAsync(modPreset.Id, false);
        await restarted.SetPresetActiveAsync(hideoutPreset.Id, false);

        Assert.That(modConfig.SpawnChance, Is.EqualTo(10));
        Assert.That(_runtimeHideoutConfig.OverrideCraftTimeSeconds, Is.EqualTo(30));
    }

    [Test]
    public async Task PresetOfAnUninstalledMod_KeepsItsValues()
    {
        var withMod = CreateServiceWithMod(new ModConfig { SpawnChance = 10 });
        await withMod.EnsurePresetsLoadedAsync();
        var preset = await SaveModPreset(withMod, new ModConfig { SpawnChance = 10 }, 75);

        await _service.EnsurePresetsLoadedAsync();
        await _service.SetPresetActiveAsync(preset.Id, true);

        Assert.That(_service.GetPreset(preset.Id)!.Configs["mod"]["SpawnChance"]!.GetValue<int>(), Is.EqualTo(75));
        Assert.That(await _service.GetPresetEntriesAsync(preset.Id), Has.Count.EqualTo(1));
    }

    private sealed record ModConfig
    {
        public int SpawnChance { get; set; }

        public string Name { get; set; } = string.Empty;
    }

    private sealed class ModConfigProvider(ModConfig config, bool usePresets) : IConfigEditorConfigProvider
    {
        public IEnumerable<ConfigEditorConfigRegistration> GetConfigs()
        {
            return [ConfigEditorConfigRegistration.Create("mod", "Mod", config) with { UsePresets = usePresets }];
        }
    }

    private ConfigEditorService CreateServiceWithMod(ModConfig modConfig, bool usePresets = true)
    {
        return new ConfigEditorService(
            _services,
            _jsonUtil,
            [new ModConfigProvider(modConfig, usePresets)],
            new MockLogger<ConfigEditorService>()
        );
    }

    private static Task<ConfigPreset> SaveModPreset(ConfigEditorService service, ModConfig modConfig, int spawnChance)
    {
        var origin = JsonSerializer.Serialize(modConfig);
        var edited = JsonSerializer.Serialize(modConfig with { SpawnChance = spawnChance });

        return service.SavePresetAsync("mod", "Spawns", origin, edited);
    }

    private sealed record SpawnEntry(string Name, bool IsBoss);

    private sealed class ListConfigProvider(List<SpawnEntry> config) : IConfigEditorConfigProvider
    {
        public IEnumerable<ConfigEditorConfigRegistration> GetConfigs()
        {
            return [ConfigEditorConfigRegistration.Create("spawns", "Spawns", config)];
        }
    }

    private async Task<ConfigPreset> SaveHideoutPreset(string name, string key, int value, ConfigEditorService? service = null)
    {
        var origin = SerializeRuntimeHideout();
        var edited = JsonNode.Parse(origin)!.AsObject();
        edited[key] = value;

        return await (service ?? _service).SavePresetAsync("HIDEOUT", name, origin, edited.ToJsonString());
    }

    private string SerializeRuntimeHideout()
    {
        return _jsonUtil.Serialize(_runtimeHideoutConfig, typeof(HideoutConfig))!;
    }

    private void WriteLegacyPreset(int overrideCraftTimeSeconds)
    {
        var snapshot = JsonNode.Parse(_jsonUtil.Serialize(_diskHideoutConfig, typeof(HideoutConfig))!)!.AsObject();
        snapshot["overrideCraftTimeSeconds"] = overrideCraftTimeSeconds;

        var legacy = new JsonObject
        {
            ["Id"] = LegacyPresetId,
            ["Name"] = "Fast crafts",
            ["Configs"] = new JsonObject
            {
                ["HIDEOUT"] = snapshot,
                ["SomeModConfig"] = new JsonObject { ["enabled"] = true },
            },
            ["CreatedAt"] = "2026-09-01T10:00:00+00:00",
            ["UpdatedAt"] = "2026-09-02T10:00:00+00:00",
        };

        Directory.CreateDirectory(_presetDirectory);
        File.WriteAllText(Path.Combine(_presetDirectory, $"{LegacyPresetId}.json"), legacy.ToJsonString());
    }

    private static void DeletePresetDirectory()
    {
        if (Directory.Exists(_presetDirectory))
        {
            Directory.Delete(_presetDirectory, recursive: true);
        }
    }
}
