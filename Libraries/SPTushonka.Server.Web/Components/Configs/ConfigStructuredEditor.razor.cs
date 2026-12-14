using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Components;
using SPTarkov.Server.Core.Utils.Json;
using SPTarkov.Server.Web.Utils;

namespace SPTarkov.Server.Web.Components.Configs;

/// <summary>
///     Config editor that shows one section at a time, with its values as fields and its nested objects as links
/// </summary>
public partial class ConfigStructuredEditor
{
    private const int MaxSearchResults = 200;
    private static readonly string[] AddTypeOptions = ["String", "Number", "Boolean", "Object", "Array", "Null"];
    private static readonly string[] ItemLabelKeys =
    [
        "name",
        "Name",
        "displayName",
        "DisplayName",
        "id",
        "_id",
        "Id",
        "type",
        "role",
        "eventType",
    ];

    private List<string> _path = [];
    private string? _search;
    private string? _newPropertyName;
    private string _newPropertyType = "String";
    private string? _shownTitle;
    private bool _shownPresetOnly;

    [Parameter]
    public string Title { get; set; } = "Config";

    [Parameter]
    public JsonNode? Value { get; set; }

    /// <summary>
    ///     JSON as it was loaded, used to mark and reset edited values. Null hides the markers
    /// </summary>
    [Parameter]
    public JsonNode? Original { get; set; }

    /// <summary>
    ///     Keys the edited preset sets in this config. Null when no preset is being edited
    /// </summary>
    [Parameter]
    public JsonObject? PresetPatch { get; set; }

    /// <summary>
    ///     The config without the edited preset, shown as the value a preset key replaces
    /// </summary>
    [Parameter]
    public JsonNode? PresetBase { get; set; }

    [Parameter]
    public string? PresetName { get; set; }

    /// <summary>
    ///     Hide everything the edited preset does not set and that has not been edited
    /// </summary>
    [Parameter]
    public bool PresetOnly { get; set; }

    [Parameter]
    public IReadOnlyDictionary<string, bool> AddableObjectPaths { get; set; } = new Dictionary<string, bool>();

    [Parameter]
    public IReadOnlySet<string> IgnoredSectionPaths { get; set; } = new HashSet<string>();

    [Parameter]
    public EventCallback<JsonNode?> ValueChanged { get; set; }

    private int RootLeafCount
    {
        get { return Value is JsonObject root ? GetChildren(root, []).Count(child => IsLeaf(child.Value)) : 0; }
    }

    private bool IsGeneralModified
    {
        get
        {
            return Value is JsonObject root
                && GetChildren(root, []).Where(child => IsLeaf(child.Value)).Any(child => IsModified(child.Path));
        }
    }

    private bool CanAddProperties
    {
        get { return !AddableObjectPaths.TryGetValue(FormatPointer(_path), out var canAdd) || canAdd; }
    }

    private bool FilteringToPreset
    {
        get { return PresetOnly && PresetPatch is not null; }
    }

    protected override void OnParametersSet()
    {
        if (_shownTitle != Title)
        {
            _shownTitle = Title;
            _path = [];
            _search = null;
        }

        if (_shownPresetOnly != FilteringToPreset)
        {
            _shownPresetOnly = FilteringToPreset;
            _search = null;

            if (FilteringToPreset && _path.Count > 0 && !IsShown(_path.Take(1).ToList()))
            {
                _path = [];
            }
        }

        if (!TryResolve(Value, _path, out _))
        {
            _path = [];
        }

        MoveToFirstSectionWhenRootIsEmpty();
    }

    // The title changes before the new config has loaded, so this runs on every update
    private void MoveToFirstSectionWhenRootIsEmpty()
    {
        if (_path.Count == 0 && Value is JsonObject root && RootLeafCount == 0)
        {
            var firstSection = GetChildren(root, []).FirstOrDefault(child => !IsLeaf(child.Value));
            _path = firstSection is null ? [] : firstSection.Path.ToList();
        }
    }

    private void Navigate(IReadOnlyList<string> path)
    {
        _path = path.ToList();
        _search = null;
    }

    private void GoBack()
    {
        Navigate(_path.Take(_path.Count - 1).ToList());
    }

    private void OnSearchChanged(string? search)
    {
        _search = search;
    }

    private async Task SetChild(ConfigJsonChild child, JsonNode? value)
    {
        if (child.Path.Count == 0)
        {
            await ValueChanged.InvokeAsync(value);
            return;
        }

        if (child.Container is JsonObject jsonObject && !ReferenceEquals(jsonObject[child.Key], value))
        {
            jsonObject[child.Key] = value;
        }
        else if (
            child.Container is JsonArray jsonArray
            && int.TryParse(child.Key, out var index)
            && !ReferenceEquals(jsonArray[index], value)
        )
        {
            jsonArray[index] = value;
        }

        await ValueChanged.InvokeAsync(Value);
    }

    // New items copy the last one, so they have the fields the config expects
    private async Task AddArrayItem(JsonArray array)
    {
        array.Add(array.Count > 0 ? array[^1]?.DeepClone() : new JsonObject());
        await ValueChanged.InvokeAsync(Value);
    }

    private async Task RemoveArrayItem(JsonArray array, string key)
    {
        if (int.TryParse(key, out var index) && index < array.Count)
        {
            array.RemoveAt(index);
            await ValueChanged.InvokeAsync(Value);
        }
    }

    private async Task AddObjectProperty(JsonObject jsonObject)
    {
        if (!CanAddProperty(jsonObject))
        {
            return;
        }

        jsonObject[_newPropertyName!.Trim()] = _newPropertyType switch
        {
            "Number" => JsonValue.Create(0),
            "Boolean" => JsonValue.Create(false),
            "Object" => new JsonObject(),
            "Array" => new JsonArray(),
            "Null" => null,
            _ => JsonValue.Create(string.Empty),
        };
        _newPropertyName = null;
        await ValueChanged.InvokeAsync(Value);
    }

    private bool CanAddProperty(JsonObject jsonObject)
    {
        return !string.IsNullOrWhiteSpace(_newPropertyName) && !jsonObject.ContainsKey(_newPropertyName.Trim());
    }

    private bool IsPlainRootList(JsonNode node)
    {
        return _path.Count == 0 && node is JsonArray && IsLeaf(node);
    }

    private List<ConfigJsonChild> GetLeafChildren(JsonNode? node)
    {
        if (node is null)
        {
            return [];
        }

        return IsPlainRootList(node)
            ? [new ConfigJsonChild(node, Title, node, [])]
            : GetChildren(node, _path).Where(child => IsLeaf(child.Value)).ToList();
    }

    // The rail already lists the root's sections. List items are repeated here so they can be removed
    private List<ConfigJsonChild> GetSectionChildren(JsonNode? node)
    {
        return node is null || (_path.Count == 0 && node is not JsonArray)
            ? []
            : GetChildren(node, _path).Where(child => !IsLeaf(child.Value)).ToList();
    }

    private IEnumerable<ConfigJsonChild> GetChildren(JsonNode container, IReadOnlyList<string> path)
    {
        if (container is JsonObject jsonObject)
        {
            foreach (var (key, value) in jsonObject)
            {
                List<string> childPath = [.. path, key];

                if (!IgnoredSectionPaths.Contains(FormatPointer(childPath)) && IsShown(childPath))
                {
                    yield return new ConfigJsonChild(container, key, value, childPath);
                }
            }
        }
        else if (container is JsonArray jsonArray)
        {
            for (var index = 0; index < jsonArray.Count; index++)
            {
                var key = index.ToString(CultureInfo.InvariantCulture);
                List<string> childPath = [.. path, key];

                if (!IgnoredSectionPaths.Contains(FormatPointer(childPath)) && IsShown(childPath))
                {
                    yield return new ConfigJsonChild(container, key, jsonArray[index], childPath);
                }
            }
        }
    }

    private List<ConfigJsonChild> SearchLeaves(JsonNode root)
    {
        var search = _search?.Trim() ?? string.Empty;
        List<ConfigJsonChild> results = [];
        Stack<ConfigJsonChild> pending = new(GetChildren(root, []).Reverse());

        while (pending.Count > 0 && results.Count < MaxSearchResults)
        {
            var child = pending.Pop();

            if (!IsLeaf(child.Value))
            {
                foreach (var grandChild in GetChildren(child.Value!, child.Path).Reverse())
                {
                    pending.Push(grandChild);
                }

                continue;
            }

            if (
                child.Key.Contains(search, StringComparison.OrdinalIgnoreCase)
                || ConfigJsonLabels.Humanize(child.Key).Contains(search, StringComparison.OrdinalIgnoreCase)
            )
            {
                results.Add(child);
            }
        }

        return results;
    }

    private bool IsModified(IReadOnlyList<string> path)
    {
        return Original is not null
            && TryResolve(Value, path, out var value)
            && (!TryResolve(Original, path, out var original) || !JsonNode.DeepEquals(value, original));
    }

    private JsonNode? GetOriginal(IReadOnlyList<string> path)
    {
        return TryResolve(Original, path, out var original) ? original : null;
    }

    private bool HasOriginalAt(IReadOnlyList<string> path)
    {
        return TryResolve(Original, path, out _);
    }

    private bool IsShown(IReadOnlyList<string> path)
    {
        return !FilteringToPreset || IsInPreset(path) || IsModified(path);
    }

    private bool IsInPreset(IReadOnlyList<string> path)
    {
        return PresetPatch is not null && TryResolve(PresetPatch, path, out _);
    }

    private string? GetPresetChip(IReadOnlyList<string> path)
    {
        return IsInPreset(path) ? PresetName : null;
    }

    private JsonNode? GetBase(IReadOnlyList<string> path)
    {
        return TryResolve(PresetBase, path, out var baseValue) ? baseValue : null;
    }

    private bool HasBaseAt(IReadOnlyList<string> path)
    {
        return TryResolve(PresetBase, path, out _);
    }

    private string GetSectionCount(ConfigJsonChild section)
    {
        if (PresetPatch is null)
        {
            return GetChildCount(section.Value);
        }

        var count = TryResolve(PresetPatch, section.Path, out var patch) ? JsonMergePatch.CountKeys(patch) : 0;
        return count == 0 ? string.Empty : count.ToString(CultureInfo.InvariantCulture);
    }

    private int RootPresetKeyCount
    {
        get { return PresetPatch is null ? 0 : PresetPatch.Count(property => property.Value is not JsonObject); }
    }

    private string GetSectionClass(string? sectionKey)
    {
        var selected = sectionKey is null ? _path.Count == 0 : _path.Count > 0 && _path[0] == sectionKey;
        return selected && string.IsNullOrWhiteSpace(_search)
            ? "config-structured-section config-structured-section-selected"
            : "config-structured-section";
    }

    private static string GetSectionLabel(ConfigJsonChild section)
    {
        if (section.Container is not JsonArray)
        {
            return ConfigJsonLabels.Humanize(section.Key);
        }

        var position = $"#{int.Parse(section.Key, CultureInfo.InvariantCulture) + 1}";

        if (section.Value is JsonObject item)
        {
            foreach (var labelKey in ItemLabelKeys)
            {
                if (
                    item[labelKey] is JsonValue labelValue
                    && labelValue.TryGetValue(out string? label)
                    && !string.IsNullOrWhiteSpace(label)
                )
                {
                    return $"{position} · {label}";
                }
            }
        }

        return position;
    }

    private static string GetChildCount(JsonNode? node)
    {
        return node switch
        {
            JsonObject jsonObject => jsonObject.Count.ToString(CultureInfo.InvariantCulture),
            JsonArray jsonArray => jsonArray.Count.ToString(CultureInfo.InvariantCulture),
            _ => string.Empty,
        };
    }

    private string FormatLocation(IReadOnlyList<string> path)
    {
        return string.Join(" › ", path.Take(path.Count - 1).Select(FormatSegment).Prepend(Title));
    }

    private static string FormatSegment(string segment)
    {
        return int.TryParse(segment, out var index) ? $"#{index + 1}" : ConfigJsonLabels.Humanize(segment);
    }

    private static bool IsLeaf(JsonNode? node)
    {
        return node switch
        {
            JsonObject => false,
            JsonArray jsonArray => jsonArray.All(item => item is null or JsonValue),
            _ => true,
        };
    }

    private static JsonNode? Resolve(JsonNode? root, IReadOnlyList<string> path)
    {
        return TryResolve(root, path, out var node) ? node : null;
    }

    private static bool TryResolve(JsonNode? root, IReadOnlyList<string> path, out JsonNode? node)
    {
        node = root;

        foreach (var segment in path)
        {
            if (node is JsonObject jsonObject && jsonObject.TryGetPropertyValue(segment, out var child))
            {
                node = child;
            }
            else if (node is JsonArray jsonArray && int.TryParse(segment, out var index) && index >= 0 && index < jsonArray.Count)
            {
                node = jsonArray[index];
            }
            else
            {
                node = null;
                return false;
            }
        }

        return root is not null;
    }

    private static string FormatPointer(IReadOnlyList<string> path)
    {
        return string.Concat(
            path.Select(segment => "/" + segment.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal))
        );
    }

    // Key is the index when the container is an array
    private sealed record ConfigJsonChild(JsonNode Container, string Key, JsonNode? Value, IReadOnlyList<string> Path);
}
