namespace SPTarkov.Server.Web.Models.Database;

public record DatabaseDetailValue(string Label, string Value, bool IsMono = false, DatabaseLink? Link = null)
{
    // Already compiled mods call this constructor, and the optional parameter does not cover them
    public DatabaseDetailValue(string Label, string Value, bool IsMono)
        : this(Label, Value, IsMono, null) { }
}
