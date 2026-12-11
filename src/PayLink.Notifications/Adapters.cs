using System.Collections.Concurrent;

namespace PayLink.Notifications;

// Development adapters. Real SMS and push delivery are out of scope, and an EF Core
// repository can replace the in-memory one without changing anything above the ports.

// Keeps notifications in memory. The (payment, template, channel) key plays the role
// of a unique index in the database.
public sealed class InMemoryNotificationRepository : INotificationRepository
{
    private readonly ConcurrentDictionary<Guid, Notification> _byId = new();
    private readonly ConcurrentDictionary<(Guid, NotificationTemplate, NotificationChannel), Guid> _outcomeKeys = new();

    public Task<bool> TryAddAsync(Notification notification, CancellationToken cancellationToken = default)
    {
        if (notification.PaymentId is { } paymentId &&
            !_outcomeKeys.TryAdd((paymentId, notification.Template, notification.Channel), notification.Id))
        {
            return Task.FromResult(false);
        }

        _byId[notification.Id] = notification;
        return Task.FromResult(true);
    }

    public Task UpdateAsync(Notification notification, CancellationToken cancellationToken = default)
    {
        _byId[notification.Id] = notification;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<Notification>> GetDueAsync(DateTimeOffset now, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Notification>>(
            _byId.Values.Where(n => n.IsDue(now)).OrderBy(n => n.NextAttemptAt).ToList());

    public Task<IReadOnlyList<Notification>> GetByPaymentAsync(Guid paymentId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Notification>>(
            _byId.Values.Where(n => n.PaymentId == paymentId).OrderBy(n => n.CreatedAt).ToList());
}

// Pretends to deliver messages and keeps them so they can be inspected (local runs and the demo).
public sealed class SimulatedNotificationSender(NotificationChannel channel) : INotificationSender
{
    private readonly ConcurrentQueue<(string Recipient, string Message)> _sent = new();

    public NotificationChannel Channel { get; } = channel;

    // Set to true to simulate the provider being down.
    public bool IsDown { get; set; }

    public IReadOnlyCollection<(string Recipient, string Message)> Sent => _sent.ToArray();

    public Task SendAsync(string recipient, string message, CancellationToken cancellationToken = default)
    {
        if (IsDown)
        {
            throw new InvalidOperationException($"{Channel} provider is unavailable.");
        }

        _sent.Enqueue((recipient, message));
        return Task.CompletedTask;
    }
}