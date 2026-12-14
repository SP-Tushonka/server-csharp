namespace SPTarkov.Server.Web.Models.Profiles;

// Needs and Unlocks are quest ids taken from start conditions
public sealed record QuestInfo(
    string Id,
    string Name,
    string TraderId,
    string Location,
    int MinLevel,
    string? Image,
    string Side,
    IReadOnlyList<QuestObjectiveInfo> Objectives,
    QuestRewardInfo Rewards,
    IReadOnlyList<string> Needs,
    IReadOnlyList<string> Unlocks
);

// Target is 1 for conditions that do not count
public sealed record QuestObjectiveInfo(string Id, string Text, string Type, int Target);

public sealed record QuestRewardInfo(
    int Experience,
    IReadOnlyList<QuestStandingReward> Standing,
    IReadOnlyList<QuestItemReward> Items,
    int OfferUnlocks
);

public sealed record QuestStandingReward(string TraderId, double Value);

// Width and Height are in stash cells
public sealed record QuestItemReward(string Name, string ShortName, string? IconUrl, int Count, int Width, int Height, string Background);

public sealed record QuestTraderInfo(string Id, string Name, string? Avatar);
