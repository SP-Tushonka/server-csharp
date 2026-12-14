using System.Globalization;
using System.Text.Json;
using SPTarkov.Server.Web.Models.Database;

namespace SPTarkov.Server.Web.Services.DatabaseBrowser;

public partial class DatabaseBrowserService
{
    private static readonly IReadOnlyDictionary<string, string> _noValues = new Dictionary<string, string>();

    private DatabaseTableDefinition BuildLocalesTable()
    {
        var locale = GetLocale();
        var rows = locale.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => BuildLocaleRow(pair.Key, pair.Value)).ToList();

        var filters = new List<DatabaseTableFilter>
        {
            new(
                "kind",
                "Kind",
                "All keys",
                [
                    new DatabaseFilterOption("Name", "Names"),
                    new DatabaseFilterOption("ShortName", "Short names"),
                    new DatabaseFilterOption("Description", "Descriptions"),
                    new DatabaseFilterOption("Other", "Everything else"),
                ],
                row => GetLocaleKeyKind(row.Id)
            ),
        };

        return new DatabaseTableDefinition(
            LocalesTableId,
            "Locale",
            "Every text key the client loads for the selected game locale. Search matches the key and the text.",
            "matching locale keys",
            [
                new DatabaseTableColumn("Key", row => row.Id, IsPrimary: true),
                new DatabaseTableColumn("Text", row => row.Subtitle),
                new DatabaseTableColumn("Refers to", row => Resolve(row.Id.Split(' ')[0])?.Title ?? string.Empty),
            ],
            filters,
            [new DatabaseStat("Keys", rows.Count.ToString("N0", CultureInfo.CurrentCulture)), new DatabaseStat("Locale", LocaleName)],
            rows
        );
    }

    private DatabaseRow BuildLocaleRow(string key, string text)
    {
        var target = key.Split(' ')[0];

        return new DatabaseRow(
            key,
            key,
            text.Length > 120 ? $"{text[..120]}…" : text,
            text,
            _noValues,
            [
                new DatabaseDetailSection(
                    "Key",
                    [new DatabaseDetailValue("Refers to", Resolve(target)?.Title ?? "n/a", Link: Resolve(target))]
                ),
            ],
            [],
            new DatabaseRowProperties(() => JsonSerializer.Serialize(new Dictionary<string, string> { [key] = text })),
            text
        );
    }

    private static string GetLocaleKeyKind(string key)
    {
        foreach (var kind in new[] { "Name", "ShortName", "Description" })
        {
            if (key.EndsWith($" {kind}", StringComparison.Ordinal))
            {
                return kind;
            }
        }

        return "Other";
    }
}
