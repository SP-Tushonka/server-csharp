using System.Text.Json;
using System.Text.Json.Nodes;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Utils;

namespace SPTarkov.Server.Core.DisabledModdedContent;

/// <summary>
///     Stored data of one profile while the handlers run. Sections of handlers that are not loaded are left as they are
/// </summary>
public sealed class DisabledModdedContentContext
{
    private const string StoredItemsSection = "storedItems";

    private readonly Dictionary<string, JsonNode> _sections;
    private readonly Func<MongoId, bool>? _isItemMissing;

    /// <summary>
    ///     Load the stored data of a profile
    /// </summary>
    /// <param name="profile">Profile to read the stored data from</param>
    /// <param name="timestamp">Current time in seconds</param>
    /// <param name="isItemMissing">OPTIONAL - Lets stored item reports name the missing templates instead of only the root item</param>
    public DisabledModdedContentContext(SptProfile profile, long timestamp, Func<MongoId, bool>? isItemMissing = null)
    {
        _sections = profile.DisabledModdedContent ?? [];
        _isItemMissing = isItemMissing;
        Timestamp = timestamp;
        StoredItems = GetSection<List<DisabledItemAssembly>>(StoredItemsSection) ?? [];
    }

    /// <summary>
    ///     Current time in seconds, used to pause timers on stored data
    /// </summary>
    public long Timestamp { get; }

    /// <summary>
    ///     Items waiting to go back into the inventory, shared by every handler
    /// </summary>
    public List<DisabledItemAssembly> StoredItems { get; }

    /// <summary>
    ///     Content stored during this run, keyed by <see cref="DisabledModdedContentCategory"/> with an id or name per piece
    /// </summary>
    public Dictionary<string, List<string>> Stored { get; } = [];

    /// <summary>
    ///     Content restored during this run, keyed by <see cref="DisabledModdedContentCategory"/> with an id or name per piece
    /// </summary>
    public Dictionary<string, List<string>> Restored { get; } = [];

    /// <summary>
    ///     Content deleted during this run because it could not be kept, keyed by <see cref="DisabledModdedContentCategory"/>
    /// </summary>
    public Dictionary<string, List<string>> Removed { get; } = [];

    /// <summary>
    ///     Content moved during this run because it no longer fits where it was, keyed by <see cref="DisabledModdedContentCategory"/>
    /// </summary>
    public Dictionary<string, List<string>> Moved { get; } = [];

    /// <summary>
    ///     True once stored content was purged during this run. Held items may then take any free stash space
    /// </summary>
    public bool Purged { get; set; }

    /// <summary>
    ///     Item stacks placed in free stash space or on the sorting table during this run
    /// </summary>
    public int MovedToFreeSpaceCount { get; private set; }

    /// <summary>
    ///     Check whether a section has data
    /// </summary>
    /// <param name="name">Section name</param>
    /// <returns>True when the section exists</returns>
    public bool HasSection(string name)
    {
        return _sections.ContainsKey(name);
    }

    /// <summary>
    ///     Read a section
    /// </summary>
    /// <param name="name">Section name</param>
    /// <typeparam name="T">Type the section was saved as</typeparam>
    /// <returns>Section contents, null when it has no data</returns>
    public T? GetSection<T>(string name)
    {
        return _sections.TryGetValue(name, out var node) ? node.Deserialize<T>(JsonUtil.JsonSerializerOptionsNoIndent) : default;
    }

    /// <summary>
    ///     Save a section
    /// </summary>
    /// <param name="name">Section name</param>
    /// <param name="value">Section contents</param>
    /// <typeparam name="T">Type to save the section as</typeparam>
    public void SetSection<T>(string name, T value)
    {
        _sections[name] = JsonSerializer.SerializeToNode(value, JsonUtil.JsonSerializerOptionsNoIndent)!;
    }

    /// <summary>
    ///     Delete a section
    /// </summary>
    /// <param name="name">Section name</param>
    public void RemoveSection(string name)
    {
        _sections.Remove(name);
    }

    /// <summary>
    ///     Queue items to go back into the inventory once all their templates exist
    /// </summary>
    /// <param name="assemblies">Items to queue</param>
    public void AddStoredItems(IEnumerable<DisabledItemAssembly> assemblies)
    {
        foreach (var assembly in assemblies)
        {
            StoredItems.Add(assembly);
            ReportStored(DisabledModdedContentCategory.Items, DescribeStoredItems(assembly));
        }
    }

    /// <summary>
    ///     Record a piece of stored content for the summary mail and the server log
    /// </summary>
    /// <param name="category">One of <see cref="DisabledModdedContentCategory"/>, or a mods own category</param>
    /// <param name="detail">Id or name that tells the server owner what it was</param>
    public void ReportStored(string category, string detail)
    {
        AddReport(Stored, category, detail);
    }

    /// <summary>
    ///     Record a piece of restored content for the summary mail and the server log
    /// </summary>
    /// <param name="category">One of <see cref="DisabledModdedContentCategory"/>, or a mods own category</param>
    /// <param name="detail">Id or name that tells the server owner what it was</param>
    public void ReportRestored(string category, string detail)
    {
        AddReport(Restored, category, detail);
    }

    /// <summary>
    ///     Record content deleted because it could not be kept, for the summary mail and the server log
    /// </summary>
    /// <param name="category">One of <see cref="DisabledModdedContentCategory"/>, or a mods own category</param>
    /// <param name="detail">Id or name that tells the server owner what it was</param>
    public void ReportRemoved(string category, string detail)
    {
        AddReport(Removed, category, detail);
    }

    /// <summary>
    ///     Record content moved because it no longer fits where it was, for the summary mail and the server log
    /// </summary>
    /// <param name="category">One of <see cref="DisabledModdedContentCategory"/>, or a mods own category</param>
    /// <param name="detail">Id or name that tells the server owner what it was</param>
    public void ReportMoved(string category, string detail)
    {
        AddReport(Moved, category, detail);
    }

    /// <summary>
    ///     Record that an item stack was placed in free stash space or on the sorting table, so the mail can tell the player
    ///     where to look
    /// </summary>
    public void ReportMovedToFreeSpace()
    {
        MovedToFreeSpaceCount++;
    }

    // A vanilla gun stored for one modded scope would otherwise be logged under the gun's template
    private string DescribeStoredItems(DisabledItemAssembly assembly)
    {
        var root = assembly.Items[0].Template.ToString();
        var missing = _isItemMissing is null
            ? []
            : assembly.Items.Where(item => _isItemMissing(item.Template)).Select(item => item.Template.ToString()).Distinct().ToList();

        return missing.Count == 0 || missing is [var only] && only == root ? root : $"{root} (missing {string.Join(" ", missing)})";
    }

    private static void AddReport(Dictionary<string, List<string>> reports, string category, string detail)
    {
        if (!reports.TryGetValue(category, out var details))
        {
            details = [];
            reports[category] = details;
        }

        details.Add(detail);
    }

    /// <summary>
    ///     Write the stored data back onto the profile
    /// </summary>
    /// <param name="profile">Profile being processed</param>
    public void SaveTo(SptProfile profile)
    {
        if (StoredItems.Count > 0)
        {
            SetSection(StoredItemsSection, StoredItems);
        }
        else
        {
            RemoveSection(StoredItemsSection);
        }

        profile.DisabledModdedContent = _sections.Count > 0 ? _sections : null;
    }
}
