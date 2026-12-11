namespace PayLink.Notifications;

public sealed class NotificationService : INotificationDispatch
{
    private readonly INotificationRepository _repository;
    private readonly IRecipientDirectory _recipients;
    private readonly IReadOnlyDictionary<NotificationChannel, INotificationSender> _senders;
    private readonly TimeProvider _time;
    private readonly NotificationOptions _options;

    public NotificationService(
        INotificationRepository repository,
        IRecipientDirectory recipients,
        IEnumerable<INotificationSender> senders,
        TimeProvider time,
        NotificationOptions options)
    {
        _repository = repository;
        _recipients = recipients;
        _senders = senders.ToDictionary(sender => sender.Channel);
        _time = time;
        _options = options;
    }

    public async Task<IReadOnlyList<Notification>> DispatchAsync(
        NotificationRequest request, CancellationToken cancellationToken = default)
    {
        var contact = await _recipients.FindAsync(request.AccountId, cancellationToken);
        if (contact is null)
        {
            return [];
        }

        var created = new List<Notification>();
        foreach (var channel in request.Channels.Distinct())
        {
            var address = contact.AddressFor(channel);
            if (string.IsNullOrWhiteSpace(address))
            {
                continue;
            }

            var notification = Notification.Create(
                request.AccountId, request.PaymentId, channel, address,
                request.Template, request.Message, _time.GetUtcNow());

            if (!await _repository.TryAddAsync(notification, cancellationToken))
            {
                continue; // already sent for this outcome, e.g. a duplicate biller callback
            }

            // Each channel is attempted on its own: SMS being down does not stop the push.
            await AttemptAsync(notification, cancellationToken);
            created.Add(notification);
        }

        return created;
    }

    public async Task<int> RetryDueAsync(CancellationToken cancellationToken = default)
    {
        var now = _time.GetUtcNow();
        var due = await _repository.GetDueAsync(now, cancellationToken);

        foreach (var notification in due)
        {
            await AttemptAsync(notification, cancellationToken);
        }

        return due.Count;
    }

    private async Task AttemptAsync(Notification notification, CancellationToken cancellationToken)
    {
        _senders.TryGetValue(notification.Channel, out var sender);
        var command = new DeliverNotificationCommand(notification, sender, _time, _options);

        await command.ExecuteAsync(cancellationToken);
        await _repository.UpdateAsync(notification, cancellationToken);
    }
}