namespace SPTarkov.Server.Web.Models.Database;

// Matches replaces the comparison with GetValue when a row belongs to several values, such as a category and its parents
public record DatabaseTableFilter(
    string Id,
    string Label,
    string AllLabel,
    IReadOnlyList<DatabaseFilterOption> Options,
    Func<DatabaseRow, string> GetValue,
    Func<DatabaseRow, string, bool>? Matches = null
);
