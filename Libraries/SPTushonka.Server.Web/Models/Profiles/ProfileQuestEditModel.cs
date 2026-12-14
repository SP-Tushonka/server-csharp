using SPTarkov.Server.Core.Models.Enums;

namespace SPTarkov.Server.Web.Models.Profiles;

public sealed class ProfileQuestEditModel
{
    public string Id { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    public QuestStatusEnum Status { get; set; }

    /// <summary>
    ///     False for quests the profile has never seen, which are listed as locked
    /// </summary>
    public bool InProfile { get; set; }

    /// <summary>
    ///     Remove the quest from the profile on save
    /// </summary>
    public bool Removed { get; set; }

    /// <summary>
    ///     Counter value per objective condition id
    /// </summary>
    public Dictionary<string, int> Progress { get; set; } = [];

    /// <summary>
    ///     Objective condition ids the profile marks complete
    /// </summary>
    public HashSet<string> Done { get; set; } = [];

    public ProfileQuestEditModel Clone()
    {
        return new ProfileQuestEditModel
        {
            Id = Id,
            Label = Label,
            Status = Status,
            InProfile = InProfile,
            Removed = Removed,
            Progress = new Dictionary<string, int>(Progress),
            Done = [.. Done],
        };
    }
}
