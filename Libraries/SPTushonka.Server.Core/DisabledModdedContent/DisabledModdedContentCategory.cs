namespace SPTarkov.Server.Core.DisabledModdedContent;

/// <summary>
///     Categories the summary mail groups content by. Each has a <c>disabled_modded_content-category-</c> locale key.
///     Mods can report their own category, which is shown as written unless a locale key for it exists
/// </summary>
public static class DisabledModdedContentCategory
{
    public const string Items = "items";
    public const string Traders = "traders";
    public const string Quests = "quests";
    public const string Mail = "mail";
    public const string Insurance = "insurance";
    public const string Customisation = "customisation";
    public const string Builds = "builds";
    public const string Crafts = "crafts";
    public const string Achievements = "achievements";
    public const string Mastering = "mastering";
}
