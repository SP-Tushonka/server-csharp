namespace SPTarkov.Server.Web.Models.Profiles;

/// <summary>
///     Item that can be sent to a player
/// </summary>
/// <param name="Tpl">Template id</param>
/// <param name="Name">Locale name</param>
/// <param name="ShortName">Locale short name</param>
/// <param name="Category">Handbook category name</param>
/// <param name="StackMaxSize">Largest stack the game allows</param>
/// <param name="IsPreset">True for weapons and armor, which are sent assembled</param>
/// <param name="RootCategoryId">Top level handbook category, such as Medication or Weapons</param>
/// <param name="Width">Inventory width in cells</param>
/// <param name="Height">Inventory height in cells</param>
/// <param name="Price">Handbook price in roubles for one item, zero when the handbook has none</param>
public sealed record GiveItemOption(
    string Tpl,
    string Name,
    string ShortName,
    string Category,
    int StackMaxSize,
    bool IsPreset,
    string RootCategoryId,
    int Width,
    int Height,
    double Price
);

public sealed record GiveItemCategory(string Id, string Name);

public sealed record GiveItemLine(string Tpl, int Count);
