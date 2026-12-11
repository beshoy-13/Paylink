namespace PayLink.Notifications;

// One message to one recipient on one channel (one row of the Notification table).
// It records every delivery attempt and decides when it has run out of retries (FR-23).
public sealed class Notification
{
    private readonly List<NotificationAttempt> _attempts = [];

    private Notification(
        Guid id,
        Guid accountId,
        Guid? paymentId,
        NotificationChannel channel,
        string recipient,
        NotificationTemplate template,
        string message,
        DateTimeOffset createdAt)
    {
        Id = id;
        AccountId = accountId;
        PaymentId = paymentId;
        Channel = channel;
        Recipient = recipient;
        Template = template;
        Message = message;
        CreatedAt = createdAt;
        NextAttemptAt = createdAt;
    }

    public Guid Id { get; }
    public Guid AccountId { get; }
    public Guid? PaymentId { get; }
    public NotificationChannel Channel { get; }
    public string Recipient { get; }
    public NotificationTemplate Template { get; }
    public string Message { get; }
    public NotificationStatus Status { get; private set; } = NotificationStatus.Pending;
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset? SentAt { get; private set; }

    // When the next attempt is due. Null once the notification is Delivered or Undelivered.
    public DateTimeOffset? NextAttemptAt { get; private set; }

    public IReadOnlyList<NotificationAttempt> Attempts => _attempts;

    // Retries made so far: the first attempt is not a retry, so this is 0 to 3.
    public int RetryCount => Math.Max(0, _attempts.Count - 1);

    public static Notification Create(
        Guid accountId,
        Guid? paymentId,
        NotificationChannel channel,
        string recipient,
        NotificationTemplate template,
        string message,
        DateTimeOffset createdAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recipient);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        return new Notification(
            Guid.NewGuid(), accountId, paymentId, channel, recipient, template, message, createdAt);
    }

    public bool IsDue(DateTimeOffset now) =>
        Status == NotificationStatus.Pending && NextAttemptAt <= now;

    public void RecordDelivered(DateTimeOffset at)
    {
        EnsurePending();
        _attempts.Add(new NotificationAttempt(_attempts.Count + 1, at, Error: null));
        Status = NotificationStatus.Delivered;
        SentAt = at;
        NextAttemptAt = null;
    }

    // After the first attempt and maxRetries retries have all failed, the notification
    // becomes Undelivered. Otherwise the next retry is scheduled retryInterval later.
    public void RecordFailedAttempt(DateTimeOffset at, string error, int maxRetries, TimeSpan retryInterval)
    {
        EnsurePending();
        _attempts.Add(new NotificationAttempt(_attempts.Count + 1, at, error));

        if (_attempts.Count > maxRetries)
        {
            Status = NotificationStatus.Undelivered;
            NextAttemptAt = null;
        }
        else
        {
            NextAttemptAt = at + retryInterval;
        }
    }

    private void EnsurePending()
    {
        if (Status != NotificationStatus.Pending)
        {
            throw new InvalidOperationException(
                $"Notification {Id} is already {Status}; no more attempts are allowed.");
        }
    }
}

// US-29: each attempt stores its number, time and error (null when it succeeded).
public sealed record NotificationAttempt(int Number, DateTimeOffset AttemptedAt, string? Error);