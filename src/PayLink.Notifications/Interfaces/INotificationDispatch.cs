namespace PayLink.Notifications;

// Public interface of the module (INotificationDispatch in the architecture diagram).
public interface INotificationDispatch
{
    // Creates one notification per channel and makes the first attempt right away.
    // Channels with no address for the customer are skipped. Duplicates are ignored.
    Task<IReadOnlyList<Notification>> DispatchAsync(
        NotificationRequest request, CancellationToken cancellationToken = default);

    // Retries every Pending notification whose next attempt is due. Called by a scheduler.
    // Returns how many attempts were made.
    Task<int> RetryDueAsync(CancellationToken cancellationToken = default);
}

public sealed record NotificationRequest(
    Guid AccountId,
    Guid? PaymentId,
    NotificationTemplate Template,
    string Message,
    IReadOnlyCollection<NotificationChannel> Channels);

// FR-23: 3 retries. Ambiguity 23: interval configurable, default 1 minute.
public sealed class NotificationOptions
{
    public bool SimulatePushTokens { get; init; } = true;
    public int MaxRetries { get; init; } = 3;
    public TimeSpan RetryInterval { get; init; } = TimeSpan.FromMinutes(1);
    public TimeSpan RetrySweepInterval { get; init; } = TimeSpan.FromSeconds(15);
}