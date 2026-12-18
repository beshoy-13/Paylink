using System.Collections.Concurrent;

namespace PayLink.Fraud;

public sealed class FraudRuntimeState
{
    private readonly ConcurrentDictionary<Guid, ConcurrentQueue<DateTimeOffset>> _attempts = new();
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _blockedUntil = new();

    public IReadOnlyList<DateTimeOffset> GetAttempts(Guid accountId) =>
        _attempts.TryGetValue(accountId, out var queue)
            ? queue.ToArray()
            : Array.Empty<DateTimeOffset>();

    public void RecordAttempt(Guid accountId, DateTimeOffset requestedAt)
    {
        var queue = _attempts.GetOrAdd(accountId, _ => new ConcurrentQueue<DateTimeOffset>());
        queue.Enqueue(requestedAt);
    }

    public DateTimeOffset? GetBlock(Guid accountId) =>
        _blockedUntil.TryGetValue(accountId, out var until) ? until : null;

    public void SetBlock(Guid accountId, DateTimeOffset until) =>
        _blockedUntil[accountId] = until;

    public void ClearExpiredBlock(Guid accountId, DateTimeOffset now)
    {
        if (_blockedUntil.TryGetValue(accountId, out var until) && now >= until)
            _blockedUntil.TryRemove(accountId, out _);
    }
}