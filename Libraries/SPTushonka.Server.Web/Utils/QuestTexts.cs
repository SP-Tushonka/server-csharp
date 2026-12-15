using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace SPTarkov.Server.Web.Utils;

public static class QuestTexts
{
    /// <summary>
    ///     Add the texts quests carry themselves to a locale. Descriptions and objectives are only found there
    /// </summary>
    /// <param name="locale">Locale to start from. Its texts win over those of a quest</param>
    /// <param name="quests">Quests to read</param>
    /// <param name="language">Language to read, with English used where a quest lacks it</param>
    /// <returns>A new locale holding both</returns>
    public static Dictionary<string, string> AddTo(Dictionary<string, string> locale, IEnumerable<Quest> quests, string language)
    {
        Dictionary<string, string> combined = new(locale);
        foreach (var quest in quests)
        {
            var texts = quest.Localization?.GetValueOrDefault(language) ?? quest.Localization?.GetValueOrDefault("en") ?? [];
            foreach (var (key, text) in texts)
            {
                if (string.IsNullOrWhiteSpace(combined.GetValueOrDefault(key)))
                {
                    combined[key] = text;
                }
            }
        }

        return combined;
    }
}
