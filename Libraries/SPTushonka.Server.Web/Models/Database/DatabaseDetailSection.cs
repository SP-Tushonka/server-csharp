namespace SPTarkov.Server.Web.Models.Database;

public record DatabaseDetailSection(string Title, IReadOnlyList<DatabaseDetailValue> Values, bool IsList = false)
{
    // Already compiled mods call this constructor, and the optional parameter does not cover them
    public DatabaseDetailSection(string Title, IReadOnlyList<DatabaseDetailValue> Values)
        : this(Title, Values, false) { }

    /// <summary>
    ///     Show one value per line, for values that read as sentences
    /// </summary>
    public bool IsList { get; init; } = IsList;
}
