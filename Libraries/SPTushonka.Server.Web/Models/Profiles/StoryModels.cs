using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;

namespace SPTarkov.Server.Web.Models.Profiles;

public enum StoryState
{
    Locked,
    Open,
    Waiting,
    Started,
    Completed,
    Failed,
}

public enum StoryRouteState
{
    Open,

    // The player already chose otherwise
    Closed,

    // The server lacks the tasks
    Missing,
}

// PlayerEndsIt is set when the routes stop at a last mission the player has to play, AtLastMission once it runs
public sealed record StoryChapterInfo(
    string Id,
    string Name,
    string? Image,
    StoryState State,
    IReadOnlyList<StoryTaskInfo> Tasks,
    bool PlayerEndsIt,
    bool AtLastMission,
    IReadOnlyList<StoryRouteInfo> Routes
);

// Objectives is empty for a step the game shows no text for. Trader is null for tasks the player gives themselves
public sealed record StoryTaskInfo(string Id, IReadOnlyList<string> Objectives, string? Trader, StoryState State, bool CanFinish);

// LabelKey is null when the chapter has only one way through
public sealed record StoryRouteInfo(string Id, string? LabelKey, StoryRouteState State);

// LastTask is the objective of the last task that was finished. Done also holds when only the player's last mission is left
public sealed record StoryPlayResult(bool Done, int TasksFinished, string LastTask);

public sealed record StoryUndoInfo(string Chapter, string? Task, long Time, bool PlayedSince);

/// <summary>
///     One way to play a chapter from start to finish
/// </summary>
/// <param name="Id">Id of the route</param>
/// <param name="ChapterId">Chapter it plays</param>
/// <param name="LabelKey">Text key of the choice, null when the chapter has only one route</param>
public sealed record StoryRoute(string Id, MongoId ChapterId, string? LabelKey = null)
{
    /// <summary>
    ///     Tasks the choice needs finished
    /// </summary>
    public IReadOnlyList<MongoId> Taken { get; init; } = [];

    /// <summary>
    ///     Tasks the choice never finishes
    /// </summary>
    public IReadOnlyList<MongoId> NotTaken { get; init; } = [];

    /// <summary>
    ///     Tasks the player fails on the way, such as by turning down an offer
    /// </summary>
    public IReadOnlyList<MongoId> Fails { get; init; } = [];

    /// <summary>
    ///     Last mission of an ending, which is left for the player. Null when the route finishes its chapter
    /// </summary>
    public MongoId? Finisher { get; init; }

    /// <summary>
    ///     Item the last mission needs that only skipped tasks would have led to
    /// </summary>
    public MongoId? MailedItem { get; init; }

    /// <summary>
    ///     Hidden quests a player finishes in a raid or a dialogue
    /// </summary>
    public IReadOnlyList<MongoId> Helpers { get; init; } = [];

    /// <summary>
    ///     Tasks that start when the player reads a note in a raid
    /// </summary>
    public IReadOnlyList<MongoId> Notes { get; init; } = [];

    public IReadOnlyList<StoryTalk> Talks { get; init; } = [];
}

/// <summary>
///     A variable the player sets in a dialogue once a quest has a status
/// </summary>
/// <param name="QuestId">Quest the dialogue belongs to</param>
/// <param name="Status">Status that opens the dialogue line</param>
/// <param name="VariableId">Variable the line sets</param>
/// <param name="Value">Value it is set to</param>
/// <param name="IsChoice">Whether another value leads to another route</param>
public sealed record StoryTalk(MongoId QuestId, QuestStatusEnum Status, MongoId VariableId, int Value, bool IsChoice = false);

/// <summary>
///     What one change to the story replaced, so it can be put back
/// </summary>
public sealed record StoryUndoEntry
{
    public required string Chapter { get; init; }

    public string? Task { get; init; }

    public required long Time { get; init; }

    public required List<StoryUndoQuest> Quests { get; init; }

    /// <summary>
    ///     Old values, null for a variable the profile did not have
    /// </summary>
    public required Dictionary<MongoId, int?> Variables { get; init; }

    /// <summary>
    ///     Old values, null for an item the profile did not have
    /// </summary>
    public required Dictionary<MongoId, bool?> CompletableItems { get; init; }

    /// <summary>
    ///     Old read states, null for a note the profile did not have. Changes saved by older versions have none
    /// </summary>
    public Dictionary<MongoId, bool?> QuestNotes { get; init; } = [];
}

/// <summary>
///     A quest record a change replaced
/// </summary>
/// <param name="Id">Quest</param>
/// <param name="Before">Record before the change, null when there was none</param>
/// <param name="After">Status after the change, null when the record was removed</param>
public sealed record StoryUndoQuest(MongoId Id, QuestStatus? Before, QuestStatusEnum? After);
