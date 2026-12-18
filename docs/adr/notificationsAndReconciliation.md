# ADR-0004: Evolve Notifications and Reconciliation to an event-driven style

- **Status:** Accepted, partially implemented.
- **Date:** 2026-12-18
- **Deciders:** PayLink team
- **Related:** ADR-0001, ADR-0002, ADR-0003

## Context

The brief requires Notifications and Reconciliation to move from in-process calls to an event-driven or service-based style, running in `docker compose`.

These two modules differ from the payment core:

- **Notifications** must never block or change a payment (hard case 5). SMS and push providers are slow and unreliable, and failed messages are retried up to 3 times (FR-23).
- **Reconciliation** is a nightly batch job that compares settlement files with payment records (FR-26) and must not compete with payment traffic for the same resources.

Both consume outcomes ("a payment completed, failed or became Unknown") and neither needs to answer the customer synchronously.

Under ADR-0002, outcome facts are represented as module-local events and integration events. RabbitMQ and MassTransit consumers now exist for Notifications. Reconciliation does not yet consume those events or have a durable production payment/repository port.

## Options considered

### Option A: Keep in-process events

- (+) No new infrastructure.
- (-) Lost events on a crash. The brief's requirement is not met.
- (-) A slow handler still shares threads and process with payments.

### Option B: Message broker (RabbitMQ with MassTransit) in compose (chosen)

Payments publishes payment outcome integration events to a broker; Notifications consumes them through its own consumers.

- (+) Durable delivery and retry; a slow or failed consumer does not slow payments.
- (+) Publishers do not change: the event contracts already exist in SharedKernel.
- (+) Matches the planned stack and works in a local compose file.
- (-) One more service to run and keep healthy; delivery is at-least-once, so consumers must be idempotent (they already are: one notification per payment, template and channel).
- (-) Eventual consistency: a customer may see a message a moment after the payment completes.

### Option C: Split Notifications and Reconciliation into separate services (own processes and databases)

- (+) Strongest isolation and independent scaling.
- (-) New images, pipelines and databases. Too much for the remaining time, and the isolation we need is available from a queue.

### Option D: Database outbox plus polling

- (+) Reliable without a broker.
- (-) Polling latency, and the brief asks for a broker or an equivalent service split.

## Decision

**Option B.** RabbitMQ with MassTransit in `docker-compose.yml`.

1. `PayLink.Api` infrastructure publishes `PaymentProcessing`, `PaymentCompleted`, `PaymentFailed` and `PaymentRefunded` integration events to the bus.
2. A consumer adapter calls the existing `PaymentNotificationHandler`, so Notifications' domain code does not change.
3. Reconciliation settlement processing is implemented in-process. It does not currently have a message-broker consumer or production persistence adapter.
4. Module-local `IEventHandler` implementations remain the Notification handler-facing path; they are called from MassTransit consumers.
5. Consumers are idempotent and both broker-level and notification-level retries are configured. The repository's notification retry state determines final `Undelivered` status.

**Event delivery rule.** Because the state is saved first and the event published second, a crash between the two can still lose an event. To close that gap, the publisher should use MassTransit's EF Core outbox. If the outbox is not completed in time, we state this limitation in the report instead of hiding it.

## Consequences

**Quality attributes**

| Attribute     | Effect                                                                                                                                                                                                              |
| ------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Performance   | Payment latency no longer includes notification work. Publishing is one asynchronous call.                                                                                                                          |
| Availability  | A notification or reconciliation failure or outage does not stop payments. Messages wait in the queue until consumers return. The broker is a new single point of failure for notifications only, not for payments. |
| Modifiability | A new consumer (for example email, or admin statistics) subscribes without touching Payments.                                                                                                                       |
| Operability   | One more compose service, healthcheck and set of credentials.                                                                                                                                                       |

**Tests:** the existing handler tests are unchanged. We add a consumer test with the MassTransit test harness (a published event reaches the handler once, and a duplicate message sends no second notification).

## Implementation status

- [x] Payment outcome contracts exist in `src/PayLink.SharedKernel/Events/`.
- [x] `PaymentNotificationHandler` handles module-local outcome events.
- [x] `rabbitmq` runs in `docker-compose.yml` with a healthcheck.
- [x] MassTransit, four Notification consumers and the EF Core bus outbox are wired in Infrastructure.
- [x] Notification retry and `Undelivered` logic are implemented and tested.
- [ ] Reconciliation has no RabbitMQ consumer or wiring.
- [ ] Reconciliation has no production repository or payment-port registration.
- [ ] Event staging failures are not fully atomic because some publishers catch and swallow staging exceptions.

## Revisit when

Reconciliation volume or notification volume justifies its own deployable service (Option C).
