using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Web.Models.Profiles;

namespace SPTarkov.Server.Web.Services;

/// <summary>
///     Keeps the last changes made to each profile's story on disk
/// </summary>
[Injectable(InjectionType.Singleton)]
public class StoryUndoStore(FileUtil fileUtil, JsonUtil jsonUtil)
{
    private const int MaxEntries = 20;
    private const string Directory = "./user/story-undo";

    /// <summary>
    ///     Get the changes that can be undone
    /// </summary>
    /// <param name="profileId">Profile to look up</param>
    /// <returns>Changes with the newest last</returns>
    public List<StoryUndoEntry> Load(MongoId profileId)
    {
        var path = GetPath(profileId);

        return fileUtil.FileExists(path) ? jsonUtil.DeserializeFromFile<List<StoryUndoEntry>>(path) ?? [] : [];
    }

    /// <summary>
    ///     Write the changes of a profile, dropping the oldest ones over the limit
    /// </summary>
    /// <param name="profileId">Profile they belong to</param>
    /// <param name="entries">Changes with the newest last</param>
    public async Task SaveAsync(MongoId profileId, List<StoryUndoEntry> entries)
    {
        if (entries.Count > MaxEntries)
        {
            entries = entries.GetRange(entries.Count - MaxEntries, MaxEntries);
        }

        await fileUtil.WriteFileAsync(GetPath(profileId), jsonUtil.Serialize(entries)!);
    }

    private static string GetPath(MongoId profileId)
    {
        return Path.Combine(Directory, $"{profileId}.json");
    }
}
