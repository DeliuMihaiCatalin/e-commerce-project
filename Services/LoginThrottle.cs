namespace GunSlop.Services;

/// <summary>
/// Brute-force protection per account: after MaxFailures wrong passwords for the same e-mail within FailureWindow,
/// that e-mail is locked for LockoutTime (even the right password is refused during the lock).
/// Unknown e-mails are counted the same way, so the answer never tells an attacker which e-mails exist.
/// The counters are kept in memory: a restart of the server clears them (the per-IP rate limit in Program.cs
/// is the second layer). Trade-off: someone can lock a known e-mail for 15 minutes by guessing wrongly on purpose.
/// </summary>
public class LoginThrottle
{
    public const int MaxFailures = 5;
    public static readonly TimeSpan FailureWindow = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan LockoutTime = TimeSpan.FromMinutes(15);
    private const int MaxEntries = 10_000;   // protects the memory when somebody tries millions of different e-mails

    private record Entry(int Failures, DateTimeOffset WindowStart, DateTimeOffset? LockedUntil);

    private readonly Dictionary<string, Entry> _entries = new();
    private readonly object _lock = new();
    private readonly TimeProvider _time;

    public LoginThrottle(TimeProvider time) => _time = time;

    /// <summary>True (and the time left) when this e-mail is locked at the moment.</summary>
    public bool IsLocked(string email, out TimeSpan retryAfter)
    {
        lock (_lock)
        {
            var now = _time.GetUtcNow();
            if (_entries.TryGetValue(email, out var e) && e.LockedUntil is { } until)
            {
                if (until > now) { retryAfter = until - now; return true; }
                _entries.Remove(email);        // the lock is over
            }
            retryAfter = TimeSpan.Zero;
            return false;
        }
    }

    public void RegisterFailure(string email)
    {
        lock (_lock)
        {
            var now = _time.GetUtcNow();
            if (_entries.Count >= MaxEntries) RemoveExpired(now);
            if (_entries.Count >= MaxEntries && !_entries.ContainsKey(email)) return;   // still full: keep the old ones

            _entries.TryGetValue(email, out var e);
            if (e is null || now - e.WindowStart > FailureWindow)
                e = new Entry(0, now, null);

            var failures = e.Failures + 1;
            _entries[email] = failures >= MaxFailures
                ? e with { Failures = failures, LockedUntil = now + LockoutTime }
                : e with { Failures = failures };
        }
    }

    public void Reset(string email)
    {
        lock (_lock) _entries.Remove(email);
    }

    private void RemoveExpired(DateTimeOffset now)
    {
        foreach (var key in _entries.Where(kv =>
                     kv.Value.LockedUntil is { } u ? u <= now : now - kv.Value.WindowStart > FailureWindow)
                     .Select(kv => kv.Key).ToList())
            _entries.Remove(key);
    }
}
