using SPTarkov.Server.Core.Models.Eft.Profile;

namespace SPTarkov.Server.Core.DisabledModdedContent;

public abstract class AbstractDisabledModdedContentHandler : IDisabledModdedContentHandler
{
    public abstract string HandlerName { get; }
    public virtual IEnumerable<Type> PrerequisiteHandlers { get; } = [];

    public abstract bool CanStore(SptProfile profile, DisabledModdedContentContext context);

    public abstract void Store(SptProfile profile, DisabledModdedContentContext context);

    public virtual bool CanRestore(SptProfile profile, DisabledModdedContentContext context)
    {
        return context.HasSection(HandlerName);
    }

    public virtual void Restore(SptProfile profile, DisabledModdedContentContext context) { }

    public virtual void Purge(SptProfile profile, DisabledModdedContentContext context)
    {
        context.RemoveSection(HandlerName);
    }

    /// <summary>
    ///     Save this handlers section, or delete it when nothing is left in it
    /// </summary>
    /// <param name="context">Stored data of the profile</param>
    /// <param name="section">Section contents</param>
    /// <param name="isEmpty">True when the section has nothing left to keep</param>
    /// <typeparam name="T">Type to save the section as</typeparam>
    protected void SaveOrRemoveSection<T>(DisabledModdedContentContext context, T section, bool isEmpty)
    {
        if (isEmpty)
        {
            context.RemoveSection(HandlerName);
        }
        else
        {
            context.SetSection(HandlerName, section);
        }
    }
}
