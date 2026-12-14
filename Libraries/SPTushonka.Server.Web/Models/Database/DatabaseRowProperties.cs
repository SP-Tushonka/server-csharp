using SPTarkov.Server.Web.Utils;

namespace SPTarkov.Server.Web.Models.Database;

/// <summary>
///     Raw JSON and flattened properties of a row, built when the row is opened
/// </summary>
/// <param name="buildJson">Creates the JSON</param>
public sealed class DatabaseRowProperties(Func<string> buildJson)
{
    // Rows stay cached for as long as the server runs, so a strong reference would never free the JSON of an opened row
    private WeakReference<string>? _json;
    private WeakReference<IReadOnlyList<DatabaseProperty>>? _properties;

    public string Json
    {
        get
        {
            if (_json is not null && _json.TryGetTarget(out var cached))
            {
                return cached;
            }

            var json = buildJson();
            _json = new WeakReference<string>(json);
            return json;
        }
    }

    public IReadOnlyList<DatabaseProperty> Properties
    {
        get
        {
            if (_properties is not null && _properties.TryGetTarget(out var cached))
            {
                return cached;
            }

            var properties = JsonPropertyFlattener.BuildProperties(Json);
            _properties = new WeakReference<IReadOnlyList<DatabaseProperty>>(properties);
            return properties;
        }
    }
}
