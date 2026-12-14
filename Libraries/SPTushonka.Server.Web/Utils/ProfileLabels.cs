namespace SPTarkov.Server.Web.Utils;

public static class ProfileLabels
{
    // The game shows these skills under names that differ from their ids
    private static readonly Dictionary<string, string> _skillNames = new(StringComparer.Ordinal)
    {
        ["MagDrills"] = "Magazine drills",
        ["WeaponTreatment"] = "Weapon maintenance",
        ["TroubleShooting"] = "Troubleshooting",
    };

    public static string Skill(string skillId)
    {
        return _skillNames.GetValueOrDefault(skillId) ?? ConfigJsonLabels.Humanize(skillId);
    }

    public static int SkillLevel(double progress)
    {
        return Math.Clamp((int)Math.Floor(Math.Max(0d, progress) / 100d), 0, 51);
    }
}
