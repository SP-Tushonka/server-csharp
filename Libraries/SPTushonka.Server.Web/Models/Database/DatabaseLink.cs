namespace SPTarkov.Server.Web.Models.Database;

public record DatabaseLink(string TableId, string RowId, string Title)
{
    /// <summary>
    ///     Deep link to the record in the database browser, relative to the app base
    /// </summary>
    public string Href
    {
        get { return $"database?table={Uri.EscapeDataString(TableId)}&id={Uri.EscapeDataString(RowId)}"; }
    }
}
