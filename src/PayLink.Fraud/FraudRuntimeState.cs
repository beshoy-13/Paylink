using System.Collections.Concurrent;

namespace PayLink.Fraud;

public sealed class FraudRuntimeState
{
    private readonly ConcurrentDictionary<Guid, AccountVelocity> _accounts = new();

    public bool IsBlocked(Guid accountId, DateTimeOffset now) =>
        _accounts.TryGetValue(accountId, out var a) && a.IsBlocked(now);

    /// <summary>Records one attempt. Returns true if the account is (now) blocked.</summary>
    public bool RegisterAttempt(
        Guid accountId, DateTimeOffset now, TimeSpan window,
        int maxAttempts, TimeSpan blockFor) =>
        _accounts.GetOrAdd(accountId, _ => new AccountVelocity())
                 .RegisterAttempt(now, window, maxAttempts, blockFor);

    public bool IsSeeded(Guid accountId) =>
        _accounts.TryGetValue(accountId, out var a) && a.IsSeeded;

    public void SeedIfNew(Guid accountId, IEnumerable<DateTimeOffset> attempts) =>
        _accounts.GetOrAdd(accountId, _ => new AccountVelocity()).SeedIfNew(attempts);

    public DateTimeOffset? GetBlockedUntil(Guid accountId, DateTimeOffset now) =>
    _accounts.TryGetValue(accountId, out var a) ? a.BlockedUntil(now) : null;

    private sealed class AccountVelocity
    {
        private readonly object _gate = new();
        private readonly Queue<DateTimeOffset> _attempts = new();
        private DateTimeOffset _blockedUntil = DateTimeOffset.MinValue;
        private bool _seeded;
        public bool IsSeeded
        {
            get { lock (_gate) return _seeded; }
        }

        public bool IsBlocked(DateTimeOffset now)
        {
            lock (_gate) return _blockedUntil > now;
        }

        public bool RegisterAttempt(
            DateTimeOffset now, TimeSpan window, int maxAttempts, TimeSpan blockFor)
        {
            lock (_gate)
            {
                if (_blockedUntil > now)
                    return true; // re-check inside the lock: closes the race

                while (_attempts.Count > 0 && now - _attempts.Peek() >= window)
                    _attempts.Dequeue();

                _attempts.Enqueue(now);
                if (_attempts.Count <= maxAttempts)
                    return false;

                _blockedUntil = now + blockFor;
                _attempts.Clear();
                return true;
            }
        }

        public void SeedIfNew(IEnumerable<DateTimeOffset> attempts)
        {
            lock (_gate)
            {
                if (_seeded) return;
                foreach (DateTimeOffset a in attempts.OrderBy(a => a))
                    _attempts.Enqueue(a);
                _seeded = true;
            }
        }

        public DateTimeOffset? BlockedUntil(DateTimeOffset now)
        {
            lock (_gate) return _blockedUntil > now ? _blockedUntil : null;
        }
    }
}