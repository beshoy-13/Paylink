# ADR-004: Move Notifications and Reconciliation events to RabbitMQ

Status: Accepted (Phase 2, week 3)
Date: 2026-12-16

## Context

Payments raises PaymentProcessing, PaymentCompleted, PaymentFailed and PaymentRefunded.
In Phase 1 the subscribers ran in-process, so a slow SMS provider or a nightly
reconciliation batch shared the request thread and the database connection with payments.
Hard case 5 needs a payment to complete even if the SMS provider is down.

Reconciliation can also resolve an Unknown payment to Completed or Refunded. It must publish
the same outcome events, rather than directly notifying customers or maintaining a second
notification implementation.

## Decision

Publish payment events through IEventPublisher (MassTransitEventPublisher) to RabbitMQ.
Consumers (PaymentCompletedConsumer, PaymentFailedConsumer, PaymentRefundedConsumer,
PaymentProcessingConsumer) call the Notifications handler. The event is written by the
MassTransit EF outbox in the same transaction as the payment change (migrations
AddMassTransitOutbox, AlignMassTransitOutboxForV8), so no event is lost or sent for a rolled-back payment.
RabbitMQ runs as a compose service with a health check; the API waits for it.

The broker is also the integration boundary for reconciliation outcomes. Payment
orchestration and the reconciliation state adapter publish the existing completion and
refund integration events; Notifications consumes them after the payment state is saved.
There is currently no separate reconciliation-event type or reconciliation consumer.

## Alternatives

| Option                              | Why not                                                              |
| ----------------------------------- | -------------------------------------------------------------------- |
| Stay in-process                     | A slow provider slows or fails payments; no retry isolation          |
| Split into microservices            | Turns the hold and payment update into a distributed transaction     |
| Database outbox with our own poller | Same guarantee, but we would write and test the dispatcher ourselves |

## Consequences

- A provider outage cannot fail or slow a payment; consumers retry with the MassTransit
  endpoint policy and notification-level retries.
- Notifications can scale or restart separately later.
- Delivery is at least once, so consumers must be idempotent (one notification per
  payment, template and channel).
- One more service to run, monitor and include in deploy and rollback.
- Notifications are eventually consistent: an SMS can arrive after the payment completes.
- The RabbitMQ and EF Core outbox configuration adds database outbox tables, bus
  monitoring, retry behavior and duplicate-message handling to the deployment.

## Implementation notes

The implementation is present in:

- `src/PayLink.Infrastructure/DependencyInjection.cs`
- `src/PayLink.Infrastructure/Events/MassTransitEventPublisher.cs`
- `src/PayLink.Infrastructure/Events/PaymentNotificationConsumers.cs`
- `src/PayLink.Notifications/PaymentNotificationHandler.cs`
- `docker-compose.yml`

The EF Core outbox is intended to stage an event in the same scoped DbContext as the
payment change. RabbitMQ delivery happens later, outside the database transaction.
MassTransit endpoint retry and the Notifications retry service isolate delivery failures
from the payment outcome.

## Current limitation

The outbox is stronger than direct publishing, but it does not eliminate all reliability
gaps. Some payment paths catch `IEventPublisher.PublishAsync` failures and continue,
allowing a committed payment to exist without a successfully staged event.
Consumer processing can also be retried or duplicated, so the notification repository
must keep its `(PaymentId, Template, Channel)` idempotency rule.
