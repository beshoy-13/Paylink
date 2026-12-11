namespace PayLink.Notifications.Tests;

// A clock the test moves by hand, so retries can be tested without waiting.
internal sealed class FakeTimeProvider(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

// A sender whose results are scripted: each queued error makes one attempt fail.
internal sealed class ScriptedSender(NotificationChannel channel) : INotificationSender
{
    private readonly Queue<string?> _results = new();

    public NotificationChannel Channel { get; } = channel;
    public List<(string Recipient, string Message)> Sent { get; } = [];
    public int Calls { get; private set; }

    // While true, every attempt fails (provider down).
    public bool AlwaysFail { get; set; }

    public ScriptedSender FailNext(int times)
    {
        for (var i = 0; i < times; i++)
        {
            _results.Enqueue("gateway timeout");
        }

        return this;
    }

    public Task SendAsync(string recipient, string message, CancellationToken cancellationToken = default)
    {
        Calls++;
        if (AlwaysFail)
        {
            throw new InvalidOperationException($"{Channel} provider is down");
        }

        if (_results.TryDequeue(out var error) && error is not null)
        {
            throw new InvalidOperationException(error);
        }

        Sent.Add((recipient, message));
        return Task.CompletedTask;
    }
}

internal sealed class FixedRecipientDirectory(Guid accountId, RecipientContact contact) : IRecipientDirectory
{
    public Task<RecipientContact?> FindAsync(Guid id, CancellationToken cancellationToken = default) =>
        Task.FromResult(id == accountId ? contact : null);
}