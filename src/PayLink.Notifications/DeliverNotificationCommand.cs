namespace PayLink.Notifications;

// Command: one delivery attempt wrapped in an object, so the same action can run now
// and again later as a retry without the caller knowing how delivery works.
internal sealed class DeliverNotificationCommand(
    Notification notification,
    INotificationSender? sender,
    TimeProvider time,
    NotificationOptions options)
{
    public async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        if (sender is null)
        {
            Fail($"No sender is configured for {notification.Channel}.");
            return;
        }

        try
        {
            await sender.SendAsync(notification.Recipient, notification.Message, cancellationToken);
            notification.RecordDelivered(time.GetUtcNow());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A provider failure is recorded, never thrown: the payment must not be affected.
            Fail(ex.Message);
        }
    }

    private void Fail(string error) =>
        notification.RecordFailedAttempt(time.GetUtcNow(), error, options.MaxRetries, options.RetryInterval);
}