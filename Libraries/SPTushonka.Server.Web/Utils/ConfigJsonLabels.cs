using System.Text;

namespace SPTarkov.Server.Web.Utils;

public static class ConfigJsonLabels
{
    /// <summary>
    ///     Turn a config key such as botRolesWithDogTags into a label such as "Bot roles with dog tags"
    /// </summary>
    /// <param name="key">Property name or index</param>
    /// <returns>The label, or the key itself for ids, indexes and keys without letters</returns>
    public static string Humanize(string key)
    {
        if (key.Length == 0 || key.StartsWith('[') || !key.Any(char.IsLetter) || IsHexId(key))
        {
            return key;
        }

        List<string> words = [];
        var current = new StringBuilder();

        for (var index = 0; index < key.Length; index++)
        {
            var character = key[index];

            if (character is '_' or '-' or ' ')
            {
                Flush(words, current);
                continue;
            }

            if (current.Length > 0 && IsWordBoundary(key, index))
            {
                Flush(words, current);
            }

            current.Append(character);
        }

        Flush(words, current);

        for (var index = 0; index < words.Count; index++)
        {
            var word = words[index];
            var isAcronym = word.Length > 1 && word.All(character => !char.IsLetter(character) || char.IsUpper(character));

            if (!isAcronym)
            {
                word = word.ToLowerInvariant();
            }

            words[index] = index == 0 ? char.ToUpperInvariant(word[0]) + word[1..] : word;
        }

        return string.Join(' ', words);
    }

    private static bool IsWordBoundary(string key, int index)
    {
        var character = key[index];
        var previous = key[index - 1];

        if (char.IsUpper(character) && (char.IsLower(previous) || char.IsDigit(previous)))
        {
            return true;
        }

        // The last capital of an acronym starts the next word, as in BTRSettings
        if (char.IsUpper(character) && char.IsUpper(previous) && index + 1 < key.Length && char.IsLower(key[index + 1]))
        {
            return true;
        }

        return char.IsDigit(character) && char.IsLetter(previous);
    }

    private static void Flush(List<string> words, StringBuilder current)
    {
        if (current.Length > 0)
        {
            words.Add(current.ToString());
            current.Clear();
        }
    }

    private static bool IsHexId(string key)
    {
        return key.Length == 24 && key.All(Uri.IsHexDigit);
    }
}
