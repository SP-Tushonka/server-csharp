namespace SPTarkov.Server.Web.Models.Profiles;

public sealed class ProfileEditModel
{
    public string Id { get; set; } = string.Empty;

    public string Username { get; set; } = string.Empty;

    public string PmcNickname { get; set; } = string.Empty;

    public int? PmcLevel { get; set; }

    public int? PmcExperience { get; set; }

    public bool HasCharacter { get; set; }

    public List<ProfileSkillEditModel> Skills { get; set; } = [];

    public List<ProfileSkillEditModel> ScavSkills { get; set; } = [];

    public List<ProfileHideoutAreaEditModel> HideoutAreas { get; set; } = [];

    public List<ProfileQuestEditModel> Quests { get; set; } = [];

    /// <summary>
    ///     Complete quests the way the game does, with the reward mail, unlocks and failed follow ups
    /// </summary>
    public bool SendQuestRewards { get; set; } = true;

    public List<ProfileTraderEditModel> Traders { get; set; } = [];

    public ProfileEditModel Clone()
    {
        return new ProfileEditModel
        {
            Id = Id,
            Username = Username,
            PmcNickname = PmcNickname,
            PmcLevel = PmcLevel,
            PmcExperience = PmcExperience,
            HasCharacter = HasCharacter,
            Skills = Skills.Select(skill => skill.Clone()).ToList(),
            ScavSkills = ScavSkills.Select(skill => skill.Clone()).ToList(),
            HideoutAreas = HideoutAreas.Select(area => area.Clone()).ToList(),
            Quests = Quests.Select(quest => quest.Clone()).ToList(),
            SendQuestRewards = SendQuestRewards,
            Traders = Traders.Select(trader => trader.Clone()).ToList(),
        };
    }
}
