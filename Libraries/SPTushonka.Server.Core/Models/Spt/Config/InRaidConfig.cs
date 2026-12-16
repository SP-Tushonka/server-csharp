using System.Text.Json.Serialization;
using SPTarkov.Server.Core.Models.Common;

namespace SPTarkov.Server.Core.Models.Spt.Config;

public record InRaidConfig : BaseConfig
{
    [JsonPropertyName("kind")]
    public override string Kind { get; set; } = "spt-inraid";

    /// <summary>
    ///     Overrides to apply to the pre-raid settings screen
    /// </summary>
    [JsonPropertyName("raidMenuSettings")]
    public required RaidMenuSettings RaidMenuSettings { get; set; }

    /// <summary>
    ///     Names of car extracts
    /// </summary>
    [JsonPropertyName("carExtracts")]
    public required HashSet<string> CarExtracts { get; set; }

    /// <summary>
    ///     Names of coop extracts
    /// </summary>
    [JsonPropertyName("coopExtracts")]
    public required HashSet<string> CoopExtracts { get; set; }

    /// <summary>
    ///     Fence rep gain from a single car extract
    /// </summary>
    [JsonPropertyName("carExtractBaseStandingGain")]
    public double CarExtractBaseStandingGain { get; set; }

    /// <summary>
    ///     Fence rep gain from a single coop extract
    /// </summary>
    [JsonPropertyName("coopExtractBaseStandingGain")]
    public double CoopExtractBaseStandingGain { get; set; }

    /// <summary>
    ///     Fence rep gain when successfully extracting as pscav
    /// </summary>
    [JsonPropertyName("scavExtractStandingGain")]
    public double ScavExtractStandingGain { get; set; }

    /// <summary>
    ///     On death should items in your secure keep their Find in raid status regardless of how you finished the raid
    /// </summary>
    [JsonPropertyName("keepFiRSecureContainerOnDeath")]
    public bool KeepFiRSecureContainerOnDeath { get; set; }

    /// <summary>
    ///     If enabled always keep found in raid status on items
    /// </summary>
    [JsonPropertyName("alwaysKeepFoundInRaidOnRaidEnd")]
    public bool AlwaysKeepFoundInRaidOnRaidEnd { get; set; }

    /// <summary>
    ///     Move the TarCoin items a player brings out of a raid into their TarCoin balance
    /// </summary>
    [JsonPropertyName("depositTarcoinsOnRaidEnd")]
    public bool DepositTarcoinsOnRaidEnd { get; set; } = true;

    /// <summary>
    ///     Notes and tapes marked as found once the tutorial raid ends, whatever the player picked up in it
    /// </summary>
    [JsonPropertyName("tutorialCompletableItems")]
    public HashSet<MongoId> TutorialCompletableItems { get; set; } = [];

    /// <summary>
    ///     Experience given once the tutorial raid ends, in place of what the player earned in it
    /// </summary>
    [JsonPropertyName("tutorialExperience")]
    public int TutorialExperience { get; set; }

    /// <summary>
    ///     Points every skill gets once the tutorial raid ends, in place of what the player trained in it
    /// </summary>
    [JsonPropertyName("tutorialSkillPoints")]
    public int TutorialSkillPoints { get; set; }
}

public record RaidMenuSettings
{
    [JsonPropertyName("aiAmount")]
    public required string AiAmount { get; set; }

    [JsonPropertyName("aiDifficulty")]
    public required string AiDifficulty { get; set; }

    [JsonPropertyName("bossEnabled")]
    public bool BossEnabled { get; set; }

    [JsonPropertyName("scavWars")]
    public bool ScavWars { get; set; }

    [JsonPropertyName("taggedAndCursed")]
    public bool TaggedAndCursed { get; set; }

    [JsonPropertyName("enablePve")]
    public bool EnablePve { get; set; }

    [JsonPropertyName("randomWeather")]
    public bool RandomWeather { get; set; }

    [JsonPropertyName("randomTime")]
    public bool RandomTime { get; set; }
}
