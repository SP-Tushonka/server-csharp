using SPTarkov.DI.Annotations;

namespace SPTarkov.Server.Web.Services;

/// <summary>
///     Makes an address wait longer after each wrong password
/// </summary>
[Injectable(InjectionType.Singleton)]
public class SignInThrottle(TimeProvider? timeProvider = null)
{
    private const int FreeTries = 5;
    private const int MaxWaitSeconds = 30;
    private static readonly TimeSpan _forgetAfter = TimeSpan.FromMinutes(15);

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly Dictionary<string, Tries> _triesByAddress = [];
    private readonly Lock _lock = new();

    /// <summary>
    ///     Count a try. Call this before checking the password, so tries sent at the same time are all counted
    /// </summary>
    /// <param name="address">Address the try came from</param>
    /// <returns>How long the address still has to wait, zero when the password may be checked</returns>
    public TimeSpan Begin(string address)
    {
        lock (_lock)
        {
            var now = _timeProvider.GetUtcNow();
            Forget(now);

            if (!_triesByAddress.TryGetValue(address, out var tries))
            {
                tries = new Tries();
                _triesByAddress[address] = tries;
            }

            if (now < tries.NextAt)
            {
                return tries.NextAt - now;
            }

            tries.Count++;
            tries.LastAt = now;
            if (tries.Count >= FreeTries)
            {
                // The count keeps growing, and without a cap the shift would wrap around to short waits again
                var exponent = Math.Min(tries.Count - FreeTries, 5);
                tries.NextAt = now.AddSeconds(Math.Min(1 << exponent, MaxWaitSeconds));
            }

            return TimeSpan.Zero;
        }
    }

    /// <summary>
    ///     Forget the tries of an address after it gave the right password
    /// </summary>
    /// <param name="address">Address to forget</param>
    public void Clear(string address)
    {
        lock (_lock)
        {
            _triesByAddress.Remove(address);
        }
    }

    private void Forget(DateTimeOffset now)
    {
        List<string> forgotten = [];
        foreach (var entry in _triesByAddress)
        {
            if (now - entry.Value.LastAt > _forgetAfter)
            {
                forgotten.Add(entry.Key);
            }
        }

        foreach (var address in forgotten)
        {
            _triesByAddress.Remove(address);
        }
    }

    private sealed class Tries
    {
        public int Count { get; set; }
        public DateTimeOffset LastAt { get; set; }
        public DateTimeOffset NextAt { get; set; }
    }
}
