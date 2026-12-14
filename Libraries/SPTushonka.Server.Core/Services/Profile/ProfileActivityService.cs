using System.Collections.Concurrent;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Spt.Services;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils;

namespace SPTarkov.Server.Core.Services.Profile;

[Injectable(InjectionType.Singleton)]
public class ProfileActivityService(TimeUtil timeUtil, SaveServer saveServer)
{
    // Keepalive arrives every 140 seconds. A longer silence means the client was closed.
    private const long MaxConnectedGapSeconds = 300;

    private readonly ConcurrentDictionary<MongoId, ProfileActivityData> _activeProfiles = [];

    public void AddActiveProfile(MongoId sessionId, long clientStartedTimestamp)
    {
        _activeProfiles.AddOrUpdate(
            sessionId,
            // On add value
            key => new ProfileActivityData
            {
                ClientStartedTimestamp = clientStartedTimestamp,
                LastActive = timeUtil.GetTimeStamp(),
                LastKeepAlive = timeUtil.GetTimeStamp(),
            },
            // On Update value, client was started before but crashed or user restarted
            (key, existingValue) =>
            {
                existingValue.ClientStartedTimestamp = clientStartedTimestamp;
                existingValue.LastActive = timeUtil.GetTimeStamp();
                existingValue.LastKeepAlive = timeUtil.GetTimeStamp();
                existingValue.RaidData = null;
                return existingValue;
            }
        );
    }

    /// <summary>
    /// Does profile exist in activity cache
    /// </summary>
    /// <param name="sessionId">Profile id to check for</param>
    /// <returns>True when profile exists in cache</returns>
    public bool ContainsActiveProfile(MongoId sessionId)
    {
        return _activeProfiles.ContainsKey(sessionId);
    }

    /// <summary>
    ///     Get when the profile last made a request
    /// </summary>
    /// <param name="sessionId">Profile id to check for</param>
    /// <returns>Unix timestamp, null when the profile has not been seen since the server started</returns>
    public long? GetLastActive(MongoId sessionId)
    {
        return _activeProfiles.TryGetValue(sessionId, out var profileActivity) ? profileActivity.LastActive : null;
    }

    /// <summary>
    /// TODO: Yes this is terrible, the other alternative is re-doing half of bot-gen which is currently doing guess-work anyway
    /// </summary>
    /// <returns>ProfileActivityRaidData</returns>
    public ProfileActivityRaidData? GetFirstProfileActivityRaidData()
    {
        return !_activeProfiles.IsEmpty ? _activeProfiles.First().Value.RaidData : null;
    }

    public ProfileActivityRaidData GetProfileActivityRaidData(MongoId sessionId)
    {
        // Handle edge cases where people might close the server but keep the client alive
        if (!ContainsActiveProfile(sessionId))
        {
            AddActiveProfile(sessionId, timeUtil.GetTimeStamp());
        }

        if (_activeProfiles.TryGetValue(sessionId, out var currentActiveProfile))
        {
            currentActiveProfile.RaidData ??= new();

            return currentActiveProfile.RaidData;
        }

        throw new Exception($"Unable to retrieve active profile for session: {sessionId}");
    }

    /// <summary>
    ///     Was the requested profile active within the last x minutes
    /// </summary>
    /// <param name="sessionId"> Profile to check </param>
    /// <param name="minutes"> Minutes to check for activity in </param>
    /// <returns> True when profile was active within past x minutes </returns>
    public bool ActiveWithinLastMinutes(MongoId sessionId, int minutes)
    {
        if (!_activeProfiles.TryGetValue(sessionId, out var profileActivity))
        {
            // No record, exit early
            return false;
        }

        return timeUtil.GetTimeStamp() - profileActivity.LastActive < minutes * 60;
    }

    /// <summary>
    ///     Get a list of profile ids that were active in the last x minutes
    /// </summary>
    /// <param name="minutes"> How many minutes from now to search for profiles </param>
    /// <returns> List of active profile ids </returns>
    public List<string> GetActiveProfileIdsWithinMinutes(int minutes)
    {
        var currentTimestamp = timeUtil.GetTimeStamp();
        var result = new List<string>();

        foreach (var (sessionId, activeProfile) in _activeProfiles)
        {
            if (!MongoId.IsValidMongoId(sessionId))
            {
                continue;
            }

            // Profile was active in last x minutes, add to return list
            if (currentTimestamp - activeProfile.LastActive < minutes * 60)
            {
                result.Add(sessionId);
            }
        }

        return result;
    }

    /// <summary>
    ///     Update the timestamp a profile was last observed active
    /// </summary>
    /// <param name="sessionId"> Profile to update </param>
    public void SetActivityTimestamp(MongoId sessionId)
    {
        if (_activeProfiles.TryGetValue(sessionId, out var currentActiveProfile))
        {
            currentActiveProfile.LastActive = timeUtil.GetTimeStamp();
        }
    }

    /// <summary>
    ///     Add the time since the previous keepalive to the account's connected time
    /// </summary>
    /// <param name="sessionId"> Profile that sent the keepalive </param>
    public void AddKeepAlive(MongoId sessionId)
    {
        // Server was restarted while the client stayed open
        if (!ContainsActiveProfile(sessionId))
        {
            AddActiveProfile(sessionId, timeUtil.GetTimeStamp());
        }

        if (!_activeProfiles.TryGetValue(sessionId, out var currentActiveProfile))
        {
            return;
        }

        lock (currentActiveProfile)
        {
            var now = timeUtil.GetTimeStamp();
            var gap = now - currentActiveProfile.LastKeepAlive;
            if (gap <= MaxConnectedGapSeconds && saveServer.ProfileExists(sessionId))
            {
                AddConnectedTime(saveServer.GetProfile(sessionId), gap);
            }

            currentActiveProfile.LastKeepAlive = now;
        }
    }

    private static void AddConnectedTime(SptProfile profile, long seconds)
    {
        if (profile.ProfileInfo is null)
        {
            return;
        }

        // Older profiles start from the value the server sent before this was tracked
        var total = profile.ProfileInfo.TotalInGame ?? profile.CharacterData?.PmcData?.Stats?.Eft?.TotalInGameTime ?? 0;
        profile.ProfileInfo.TotalInGame = total + seconds;
    }

    /// <summary>
    ///     Flag the profile as in a raid or back out of one
    /// </summary>
    /// <param name="sessionId"> Profile to update </param>
    /// <param name="inRaid"> True when a raid starts, false when it ends </param>
    public void SetInRaid(MongoId sessionId, bool inRaid)
    {
        if (_activeProfiles.TryGetValue(sessionId, out var currentActiveProfile))
        {
            currentActiveProfile.InRaid = inRaid;
        }
    }

    /// <summary>
    ///     Check whether the profile is in a raid. A client that crashed mid raid stays flagged until its next raid ends
    /// </summary>
    /// <param name="sessionId"> Profile to check </param>
    /// <returns> True between the raid start and end requests </returns>
    public bool IsInRaid(MongoId sessionId)
    {
        return _activeProfiles.TryGetValue(sessionId, out var currentActiveProfile) && currentActiveProfile.InRaid;
    }

    public IReadOnlyList<ProfileActiveClientMods> GetProfileActiveClientMods(MongoId sessionId)
    {
        if (!ContainsActiveProfile(sessionId))
        {
            return [];
        }

        if (_activeProfiles.TryGetValue(sessionId, out var currentActiveProfile))
        {
            return currentActiveProfile.ActiveClientMods;
        }

        throw new Exception($"Unable to retrieve active client mods for session: {sessionId}");
    }

    public void SetProfileActiveClientMods(MongoId sessionId, IReadOnlyList<ProfileActiveClientMods> activeClientMods)
    {
        if (!ContainsActiveProfile(sessionId))
        {
            AddActiveProfile(sessionId, timeUtil.GetTimeStamp());
        }

        if (_activeProfiles.TryGetValue(sessionId, out var currentActiveProfile))
        {
            currentActiveProfile.ActiveClientMods = activeClientMods;
        }
    }
}
