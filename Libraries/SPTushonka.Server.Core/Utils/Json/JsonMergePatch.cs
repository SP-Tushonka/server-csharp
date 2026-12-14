using System.Text.Json.Nodes;

namespace SPTarkov.Server.Core.Utils.Json;

/// <summary>
///     JSON merge patch as described in RFC 7396. A null value removes its key and lists are replaced whole.
/// </summary>
public static class JsonMergePatch
{
    /// <summary>
    ///     Apply a patch to a target node. The target is modified in place when it is an object.
    /// </summary>
    /// <param name="target">Node to patch</param>
    /// <param name="patch">Patch to apply</param>
    /// <returns>The patched node</returns>
    public static JsonNode? Apply(JsonNode? target, JsonNode? patch)
    {
        if (patch is not JsonObject patchObject)
        {
            return patch?.DeepClone();
        }

        var result = target as JsonObject ?? [];

        foreach (var (key, patchValue) in patchObject)
        {
            if (patchValue is null)
            {
                result.Remove(key);
                continue;
            }

            if (patchValue is JsonObject && result[key] is JsonObject existing)
            {
                Apply(existing, patchValue);
                continue;
            }

            result[key] = Apply(null, patchValue);
        }

        return result;
    }

    /// <summary>
    ///     Build the patch that turns source into target
    /// </summary>
    /// <param name="source">Node the patch will be applied to</param>
    /// <param name="target">Node the patch should produce</param>
    /// <param name="includeRemovals">Emit nulls for keys missing from target. Off when target is a partial or older document</param>
    /// <returns>Patch object, empty when nothing differs</returns>
    public static JsonObject Create(JsonObject source, JsonObject target, bool includeRemovals = true)
    {
        JsonObject patch = [];

        foreach (var (key, targetValue) in target)
        {
            if (!source.TryGetPropertyValue(key, out var sourceValue))
            {
                if (targetValue is not null)
                {
                    patch[key] = targetValue.DeepClone();
                }

                continue;
            }

            if (sourceValue is JsonObject sourceObject && targetValue is JsonObject targetObject)
            {
                var childPatch = Create(sourceObject, targetObject, includeRemovals);

                if (childPatch.Count > 0)
                {
                    patch[key] = childPatch;
                }

                continue;
            }

            if (!JsonNode.DeepEquals(sourceValue, targetValue))
            {
                patch[key] = targetValue?.DeepClone();
            }
        }

        if (includeRemovals)
        {
            foreach (var (key, _) in source)
            {
                if (!target.ContainsKey(key))
                {
                    patch[key] = null;
                }
            }
        }

        return patch;
    }

    /// <summary>
    ///     Combine two patches into one that does the same as applying both in order
    /// </summary>
    /// <param name="first">Patch applied first</param>
    /// <param name="second">Patch applied second, which wins where both set a key</param>
    /// <returns>The combined patch, removals included</returns>
    public static JsonObject Combine(JsonObject first, JsonObject second)
    {
        var result = first.DeepClone().AsObject();

        foreach (var (key, secondValue) in second)
        {
            result[key] =
                secondValue is JsonObject secondObject && result[key] is JsonObject firstObject
                    ? Combine(firstObject, secondObject)
                    : secondValue?.DeepClone();
        }

        return result;
    }

    /// <summary>
    ///     Build a patch with the same keys as the given patch, holding the values source has at those keys.
    ///     Applying it restores the values a patch touched.
    /// </summary>
    /// <param name="source">Node to read values from</param>
    /// <param name="patch">Patch whose keys to select</param>
    /// <returns>Patch of source values, null where source has no value</returns>
    public static JsonObject Select(JsonNode? source, JsonObject patch)
    {
        var sourceObject = source as JsonObject;
        JsonObject selection = [];

        foreach (var (key, patchValue) in patch)
        {
            JsonNode? sourceValue = null;
            sourceObject?.TryGetPropertyValue(key, out sourceValue);

            selection[key] =
                patchValue is JsonObject patchObject && sourceValue is JsonObject
                    ? Select(sourceValue, patchObject)
                    : sourceValue?.DeepClone();
        }

        return selection;
    }

    /// <summary>
    ///     Count the values a patch sets or removes
    /// </summary>
    /// <param name="patch">Patch to count</param>
    /// <returns>Number of values</returns>
    public static int CountKeys(JsonNode? patch)
    {
        if (patch is not JsonObject patchObject)
        {
            return 1;
        }

        var count = 0;

        foreach (var (_, value) in patchObject)
        {
            count += CountKeys(value);
        }

        return count;
    }
}
