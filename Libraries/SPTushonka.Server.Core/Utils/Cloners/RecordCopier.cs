using System.Collections.Concurrent;
using System.Reflection;

namespace SPTarkov.Server.Core.Utils.Cloners;

/// <summary>
///     Shallow copies of model records. The build adds an ExtensionData field to every model after compiling,
///     so a record <c>with</c> expression leaves it out and it is copied here instead.
/// </summary>
public static class RecordCopier
{
    private static readonly ConcurrentDictionary<Type, FieldInfo?> _extensionDataFields = new();

    /// <summary>
    ///     Copy a record and its extension data. Reference properties stay shared with the source.
    /// </summary>
    public static T? Copy<T>(T? source)
        where T : class
    {
        if (source is null)
        {
            return null;
        }

        var copy = CloneMethod<T>.Invoke(source);
        var field = _extensionDataFields.GetOrAdd(
            source.GetType(),
            static type => type.GetField("_extensionData", BindingFlags.Instance | BindingFlags.NonPublic)
        );

        // Reading the property would create an empty dictionary on the source. The field does not
        if (field?.GetValue(source) is Dictionary<string, object> extensionData && extensionData.Count > 0)
        {
            field.SetValue(copy, new Dictionary<string, object>(extensionData));
        }

        return copy;
    }

    private static class CloneMethod<T>
        where T : class
    {
        public static readonly Func<T, T> Invoke =
            (Func<T, T>)
                Delegate.CreateDelegate(
                    typeof(Func<T, T>),
                    typeof(T).GetMethod("<Clone>$", BindingFlags.Public | BindingFlags.Instance)
                        ?? throw new InvalidOperationException($"{typeof(T).Name} is not a record")
                );
    }
}
