using System.Text.Json.Serialization;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;

namespace SPTarkov.Server.Core.DisabledModdedContent;

/// <summary>
///     An item and everything mounted on it, stored as one unit so a weapon never comes back half built
/// </summary>
public record DisabledItemAssembly
{
    /// <summary>
    ///     Root item first. The root keeps its original parent, slot and location
    /// </summary>
    [JsonPropertyName("items")]
    public required List<Item> Items { get; set; }

    /// <summary>
    ///     Valid items that lost their container. They only need free space in the stash or on the sorting table
    /// </summary>
    [JsonPropertyName("rescued")]
    public bool Rescued { get; set; }

    [JsonPropertyName("insuredItems")]
    public List<InsuredItem>? InsuredItems { get; set; }

    [JsonPropertyName("fastPanel")]
    public Dictionary<string, MongoId>? FastPanel { get; set; }

    [JsonPropertyName("favoriteItems")]
    public List<MongoId>? FavoriteItems { get; set; }

    /// <summary>
    ///     Id of the default pockets put in place of stored pockets
    /// </summary>
    [JsonPropertyName("replacedBy")]
    public MongoId? ReplacedBy { get; set; }

    /// <summary>
    ///     Held because it was outside the stash grid. It only goes back to its own cells, or into free stash space once purged
    /// </summary>
    [JsonPropertyName("waitsForStash")]
    public bool WaitsForStash { get; set; }
}

public record DisabledInventorySection
{
    /// <summary>
    ///     Missing stash template and the template put in its place
    /// </summary>
    [JsonPropertyName("stash")]
    public DisabledCustomisationChoice? Stash { get; set; }
}

public record DisabledMasteringSection
{
    [JsonPropertyName("pmc")]
    public List<MasterySkill> Pmc { get; set; } = [];

    [JsonPropertyName("scav")]
    public List<MasterySkill> Scav { get; set; } = [];
}

/// <summary>
///     Result of pulling missing items out of a flat item list
/// </summary>
public record DisabledItemExtraction
{
    /// <summary>
    ///     Assemblies with a missing item in them, already removed from the list
    /// </summary>
    public List<DisabledItemAssembly> Stored { get; } = [];

    /// <summary>
    ///     Valid root items still in the list whose container was stored
    /// </summary>
    public List<Item> Rescued { get; } = [];
}

public record DisabledTraderSection
{
    [JsonPropertyName("pmc")]
    public Dictionary<MongoId, TraderInfo> Pmc { get; set; } = [];

    [JsonPropertyName("scav")]
    public Dictionary<MongoId, TraderInfo> Scav { get; set; } = [];
}

public record DisabledAchievementSection
{
    /// <summary>
    ///     Completed achievements, keyed by achievement id with the time they were completed
    /// </summary>
    [JsonPropertyName("completed")]
    public Dictionary<MongoId, long> Completed { get; set; } = [];

    [JsonPropertyName("counters")]
    public Dictionary<MongoId, TaskConditionCounter> Counters { get; set; } = [];
}

public record DisabledInsuranceSection
{
    [JsonPropertyName("packages")]
    public List<DisabledInsurancePackage> Packages { get; set; } = [];

    [JsonPropertyName("insuredItems")]
    public List<InsuredItem> InsuredItems { get; set; } = [];
}

public record DisabledInsurancePackage
{
    [JsonPropertyName("storedAt")]
    public long StoredAt { get; set; }

    [JsonPropertyName("package")]
    public required Insurance Package { get; set; }
}

public record DisabledDialogue
{
    [JsonPropertyName("storedAt")]
    public long StoredAt { get; set; }

    [JsonPropertyName("traderId")]
    public MongoId TraderId { get; set; }

    [JsonPropertyName("dialogue")]
    public required Dialogue Dialogue { get; set; }
}

public record DisabledQuest
{
    [JsonPropertyName("status")]
    public required QuestStatus Status { get; set; }

    [JsonPropertyName("counters")]
    public Dictionary<MongoId, TaskConditionCounter> Counters { get; set; } = [];
}

public record DisabledCustomisationSection
{
    [JsonPropertyName("unlocks")]
    public List<CustomisationStorage> Unlocks { get; set; } = [];

    /// <summary>
    ///     Outfit parts the player was wearing, keyed by body part name
    /// </summary>
    [JsonPropertyName("worn")]
    public Dictionary<string, DisabledCustomisationChoice> Worn { get; set; } = [];

    /// <summary>
    ///     Hideout customisation in use, keyed by area customisation type
    /// </summary>
    [JsonPropertyName("hideout")]
    public Dictionary<string, DisabledCustomisationChoice> Hideout { get; set; } = [];

    /// <summary>
    ///     Mannequin poses, keyed by the mannequin they were set on
    /// </summary>
    [JsonPropertyName("mannequinPoses")]
    public Dictionary<MongoId, MongoId> MannequinPoses { get; set; } = [];
}

public record DisabledCustomisationChoice
{
    [JsonPropertyName("original")]
    public MongoId Original { get; set; }

    /// <summary>
    ///     Default put in its place. A different value on the profile means the player has picked something else since
    /// </summary>
    [JsonPropertyName("replacedWith")]
    public MongoId? ReplacedWith { get; set; }
}

public record DisabledBuildSection
{
    [JsonPropertyName("weapon")]
    public List<WeaponBuild> Weapon { get; set; } = [];

    [JsonPropertyName("equipment")]
    public List<EquipmentBuild> Equipment { get; set; } = [];

    [JsonPropertyName("magazine")]
    public List<MagazineBuild> Magazine { get; set; } = [];
}
