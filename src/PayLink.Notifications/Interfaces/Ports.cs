namespace PayLink.Notifications;

// Outbound ports. The module defines what it needs; adapters (SMS gateway, push service,
// EF Core, Accounts) implement them, so dependencies point inwards.

// Sends one message on one channel. Throws when delivery fails; the error text is recorded.
public interface INotificationSender
{
    NotificationChannel Channel { get; }
    Task SendAsync(string recipient, string message, CancellationToken cancellationToken = default);
}

public interface INotificationRepository
{
    // Saves a new notification. Returns false, and saves nothing, when a notification for the
    // same payment, template and channel already exists (one message per outcome, US-28).
    Task<bool> TryAddAsync(Notification notification, CancellationToken cancellationToken = default);

    Task UpdateAsync(Notification notification, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Notification>> GetDueAsync(DateTimeOffset now, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Notification>> GetByPaymentAsync(Guid paymentId, CancellationToken cancellationToken = default);
}

// Where to reach a customer. Accounts owns this data; an adapter in the API wiring reads it.
public interface IRecipientDirectory
{
    Task<RecipientContact?> FindAsync(Guid accountId, CancellationToken cancellationToken = default);
}

public sealed record RecipientContact(string? PhoneNumber, string? PushToken, string? Email = null)
{
    public string? AddressFor(NotificationChannel channel) => channel switch
    {
        NotificationChannel.Sms => PhoneNumber,
        NotificationChannel.Push => PushToken,
        NotificationChannel.Email => Email,
        _ => null
    };
}