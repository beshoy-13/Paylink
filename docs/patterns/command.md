# Command pattern: notification delivery

## Intent

The first notification send and every later retry must share the same attempt behavior. A failed send is retried at a configurable interval and eventually becomes `Undelivered`.

## Where it lives

- Command: `src/PayLink.Notifications/DeliverNotificationCommand.cs`
- Command caller: `src/PayLink.Notifications/NotificationService.cs`
- Retry scheduler: `src/PayLink.Infrastructure/Notifications/NotificationRetryHostedService.cs`
- Attempt state: `src/PayLink.Notifications/Notification.cs`

## How it works

`NotificationService.AttemptAsync` creates a `DeliverNotificationCommand` for one attempt. The command:

1. Finds the configured sender for the notification channel.
2. Calls `SendAsync`.
3. Records success or a provider failure in `Notification`.
4. Schedules another attempt or marks the notification `Undelivered` after the configured retry limit.

`NotificationRetryHostedService` periodically asks `INotificationDispatch.RetryDueAsync` for due notifications. `TimeProvider` supplies the current time for scheduling and tests, so retry behavior can run against a fake clock.

## Why this pattern

- Initial sends and retries execute the same command logic.
- Provider exceptions are contained inside the command and do not propagate to payment processing.
- Scheduling values and retry limits come from `NotificationOptions`.
- The notification can retain a per-attempt history with timestamps and provider errors.

## Trade-offs

- Each attempt creates a short-lived command object.
- The command is thin because it represents one attempt rather than a reusable undoable operation.
- The retry sweep is periodic, so due notifications are processed with polling latency.
- Provider send semantics and final timeout behavior remain infrastructure concerns.

## Honest limit

The command is created for one attempt and discarded afterward. It does not provide a queue or an undo operation, so the pattern is limited but keeps the delivery action explicit and consistent across initial and retry paths.

## Tests

`NotificationTests`, `PaymentNotificationTests`, and `NotificationRetryRegistrationTests` cover delivery, retry timing, sender failure, final `Undelivered` state, and hosted-service registration.
