namespace SPTarkov.Server.Core.Extensions;

public static class PrerequisiteSortExtensions
{
    /// <summary>
    ///     Sort items so each one comes after everything it lists as a prerequisite
    /// </summary>
    /// <param name="items">Items to sort</param>
    /// <param name="getPrerequisites">Gets the types an item has to come after</param>
    /// <typeparam name="T">Shared type of the items</typeparam>
    /// <returns>Sorted items</returns>
    public static List<T> SortByPrerequisites<T>(this IEnumerable<T> items, Func<T, IEnumerable<Type>> getPrerequisites)
        where T : notnull
    {
        var sorted = new List<T>();
        var visited = new Dictionary<Type, bool>();
        var itemList = items.ToList();
        var itemsByType = itemList.ToDictionary(item => item.GetType());

        foreach (var item in itemList)
        {
            Visit(item, getPrerequisites, itemsByType, visited, sorted);
        }

        return sorted;
    }

    private static void Visit<T>(
        T item,
        Func<T, IEnumerable<Type>> getPrerequisites,
        Dictionary<Type, T> itemsByType,
        Dictionary<Type, bool> visited,
        List<T> sorted
    )
        where T : notnull
    {
        var type = item.GetType();

        if (visited.TryGetValue(type, out var isFinished))
        {
            if (isFinished)
            {
                return;
            }

            throw new InvalidOperationException($"Cycle detected in prerequisites involving: {type.Name}");
        }

        visited[type] = false;

        foreach (var prerequisiteType in getPrerequisites(item))
        {
            if (!itemsByType.TryGetValue(prerequisiteType, out var prerequisite))
            {
                throw new InvalidOperationException($"'{type.Name}' depends on missing prerequisite: {prerequisiteType.Name}");
            }

            Visit(prerequisite, getPrerequisites, itemsByType, visited, sorted);
        }

        visited[type] = true;
        sorted.Add(item);
    }
}
