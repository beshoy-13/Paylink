# Observer pattern: payment notifications

## Intent

The customer must receive payment outcome notifications, while the Payments module must not depend on SMS or push-provider implementations. A notification failure must also be isolated from the payment lifecycle.

## Where it lives

- Event contract: `src/PayLink.SharedKernel/Events/IEventPublisher.cs`
- MassTransit publisher: `src/PayLink.Infrastructure/Events/MassTransitEventPublisher.cs`
- Integration events and consumers: `src/PayLink.Infrastructure/Events/`
- Notification observer: `src/PayLink.Notifications/PaymentNotificationHandler.cs`
- Notification dispatch: `src/PayLink.Notifications/NotificationService.cs`

## How it works

Payments publishes `PaymentProcessing`, `PaymentCompleted`, `PaymentFailed`, and `PaymentRefunded` integration events through `IEventPublisher`. MassTransit sends those events to RabbitMQ; the EF Core bus outbox stages them with the business-state persistence.

Each integration-event consumer translates the message into a module-local event and calls `PaymentNotificationHandler`. The handler creates the appropriate SMS and push notification requests. Notification delivery is recorded independently from the payment, and duplicate outcomes are ignored by the repository's unique `(PaymentId, Template, Channel)` rule.

| Outcome | Event | Notification template |
| --- | --- | --- |
| Biller result is unknown | `PaymentProcessing` | `PaymentProcessing` |
| Payment completes | `PaymentCompleted` | `PaymentCompleted` |
| Hold is released and payment is refunded | `PaymentRefunded` | `PaymentRefunded` |
| Payment fails but hold release is not confirmed | `PaymentFailed` | `PaymentFailed` |

A provider exception is converted into a failed notification attempt and returned to the notification service. It is not thrown back into payment processing.

## Why this pattern

- Payments publishes facts without knowing SMS, push, or notification infrastructure.
- Outcome handling can grow with more observers or event consumers without changing the payment aggregate.
- Provider failures remain recoverable notification failures rather than payment-state failures.
- Duplicate events do not create duplicate customer messages for the same payment, template, and channel.

## Trade-offs

- Notification delivery is eventually consistent and can trail the payment state.
- The EF Core outbox improves reliability but does not guarantee exactly-once delivery.
- RabbitMQ, consumers, and notification retries add operational complexity.
- `PaymentNotificationHandler` currently dispatches only SMS and push; provider-specific behavior remains in notification infrastructure.

## Tests

`PaymentEventMessagingTests` verifies event publication and consumption. `PaymentNotificationTests` and `EfNotificationRepositoryTests` cover dispatch, provider failures, retries, and duplicate notification protection.
