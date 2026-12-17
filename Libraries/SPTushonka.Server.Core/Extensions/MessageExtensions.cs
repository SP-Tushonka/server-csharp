using SPTarkov.Server.Core.Models.Eft.Profile;

namespace SPTarkov.Server.Core.Extensions;

public static class MessageExtensions
{
    /// <summary>
    ///     Check whether the time to collect the items of a mail has run out. A mail without a storage time never expires
    /// </summary>
    /// <param name="message">Mail to check</param>
    /// <param name="timestamp">Unix time in seconds to check against</param>
    /// <returns>True when the items can no longer be collected</returns>
    public static bool HasExpired(this Message message, long timestamp)
    {
        return message.MaxStorageTime > 0 && timestamp > message.DateTime + message.MaxStorageTime;
    }
}
