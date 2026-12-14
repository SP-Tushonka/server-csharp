namespace SPTarkov.Server.Web.Utils;

public static class ModPageLabels
{
    /// <summary>
    ///     Get two letters for a mod's badge, so "Lots of Loot Redux" reads LL and "SAIN" reads SA
    /// </summary>
    /// <param name="name">Mod name</param>
    /// <returns>The letters in capitals</returns>
    public static string GetInitials(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(word => char.IsUpper(word[0]) || char.IsDigit(word[0]))
            .ToList();
        var initials =
            words.Count > 1 ? $"{words[0][0]}{words[1][0]}"
            : name.Length > 1 ? name[..2]
            : name;
        return initials.ToUpperInvariant();
    }
}
