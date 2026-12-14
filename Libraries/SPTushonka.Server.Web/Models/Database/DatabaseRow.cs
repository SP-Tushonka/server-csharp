namespace SPTarkov.Server.Web.Models.Database;

public sealed record DatabaseRow(
    string Id,
    string Title,
    string Subtitle,
    string Description,
    IReadOnlyDictionary<string, string> Values,
    IReadOnlyList<DatabaseDetailSection> DetailSections,
    IReadOnlyList<DatabaseChip> Chips,
    DatabaseRowProperties PropertySource,
    string SearchText
)
{
    /// <summary>
    ///     Server relative image path, such as a quest icon or trader avatar
    /// </summary>
    public string? ImageUrl { get; init; }

    /// <summary>
    ///     The trader's assort, built the first time it is browsed
    /// </summary>
    public Lazy<DatabaseTraderAssort>? Assort { get; init; }

    public IReadOnlyList<DatabaseProperty> Properties
    {
        get { return PropertySource.Properties; }
    }

    public string PropertiesJson
    {
        get { return PropertySource.Json; }
    }
}
