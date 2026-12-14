namespace SPTarkov.Server.Web.Models.Database;

/// <summary>
///     Record that refers to the one being viewed, such as a quest that asks for an item
/// </summary>
/// <param name="Group">Heading the record is listed under</param>
/// <param name="Link">Link to the record</param>
/// <param name="Detail">Short note about the reference, such as a count</param>
public record DatabaseRelation(string Group, DatabaseLink Link, string? Detail = null);
