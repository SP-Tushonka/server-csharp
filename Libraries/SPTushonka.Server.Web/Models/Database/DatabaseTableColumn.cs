namespace SPTarkov.Server.Web.Models.Database;

public record DatabaseTableColumn(string Header, Func<DatabaseRow, string> GetValue, bool IsPrimary = false, bool IsMono = false)
{
    /// <summary>
    ///     Right aligns the column, for counts and prices
    /// </summary>
    public bool IsNumber { get; init; }
}
