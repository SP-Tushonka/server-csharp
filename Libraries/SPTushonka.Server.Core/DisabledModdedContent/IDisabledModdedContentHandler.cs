using SPTarkov.Server.Core.Models.Eft.Profile;

namespace SPTarkov.Server.Core.DisabledModdedContent;

/// <summary>
///     Moves profile data out of the way while the content it depends on is missing and puts it back when that content returns.
///     Runs on every profile as the last step of server startup
/// </summary>
public interface IDisabledModdedContentHandler
{
    /// <summary>
    ///     Key the handlers data is saved under in the profile. Changing it leaves the old data stranded
    /// </summary>
    string HandlerName { get; }

    /// <summary>
    ///     Handlers that need to run before this one
    /// </summary>
    IEnumerable<Type> PrerequisiteHandlers { get; }

    /// <summary>
    ///     Check whether the profile has anything that needs storing
    /// </summary>
    /// <param name="profile">Profile being processed</param>
    /// <param name="context">Stored data of the profile</param>
    /// <returns>True when <see cref="Store"/> should run</returns>
    bool CanStore(SptProfile profile, DisabledModdedContentContext context);

    /// <summary>
    ///     Move data that depends on missing content from the profile into the context
    /// </summary>
    /// <param name="profile">Profile being processed</param>
    /// <param name="context">Stored data of the profile</param>
    void Store(SptProfile profile, DisabledModdedContentContext context);

    /// <summary>
    ///     Check whether anything stored can go back into the profile
    /// </summary>
    /// <param name="profile">Profile being processed</param>
    /// <param name="context">Stored data of the profile</param>
    /// <returns>True when <see cref="Restore"/> should run</returns>
    bool CanRestore(SptProfile profile, DisabledModdedContentContext context);

    /// <summary>
    ///     Move data whose content exists again from the context back into the profile
    /// </summary>
    /// <param name="profile">Profile being processed</param>
    /// <param name="context">Stored data of the profile</param>
    void Restore(SptProfile profile, DisabledModdedContentContext context);

    /// <summary>
    ///     Give up on stored data for mods that are gone for good. Runs only when the purge config option is on
    /// </summary>
    /// <param name="profile">Profile being processed</param>
    /// <param name="context">Stored data of the profile</param>
    void Purge(SptProfile profile, DisabledModdedContentContext context);
}
