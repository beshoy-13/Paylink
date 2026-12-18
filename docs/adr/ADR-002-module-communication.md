# ADR-002: Module Communication

## Status

Partially Implemented.

The repository implements public contracts for synchronous collaboration, three payment integration-event contracts, three MassTransit consumers, and EF Core bus-outbox configuration. However, payment event-staging failures are currently logged and swallowed, so payment state can be persisted without its required event. The production API also does not register `PaymentOrchestrator` or provide a production `IWalletLocator`, and Reconciliation has no production payment port. These gaps prevent the design from being recorded as fully implemented.

## Date

2026-12-18

## Context

PayLink is a modular monolith, as decided in [ADR-001](./ADR-001-architecture-and-design-style.md). Its modules run in one process and share one PostgreSQL database, but they are not supposed to expose their internal services or persistence implementations to one another.

Different interactions have different requirements:

- The payment workflow often needs an **immediate answer**: the fee for an amount, whether a biller service is active, whether fraud allows a payment, or whether funds were reserved.
- Other outcomes only need to be **announced after they have happened**: a payment became `Unknown`, reached `Completed`, or was refunded. Notifications can react later without blocking the payment.
- Payment state and event publication must be coordinated so that a successfully saved payment does not lose its outcome notification if RabbitMQ is temporarily unavailable.

The older `docs/design/architecture-diagram.puml` describes payment notifications as in-process events and states that no RabbitMQ broker is introduced in Phase 1. The current code has moved beyond that note: it uses `IEventPublisher`, `MassTransitEventPublisher`, RabbitMQ configuration, and MassTransit EF Core outbox tables. This ADR documents the current implementation.

## Problem Being Addressed

The team needed a communication policy that satisfies three constraints at once:

1. A caller that requires a result must be able to obtain it synchronously through a stable module contract.
2. A module must not reach into another module's internal services, entities, repositories, or DbContext to obtain that result.
3. An event describing a completed business fact must not be published separately from the state change it describes in a way that permits a permanent dual-write failure.

A further complication is that synchronous calls and integration events are not interchangeable. A call implies that the caller needs a response before continuing and shares some responsibility for failure handling. An integration event records a fact that has already happened; consumers may process it later, retry, or fail without changing the publisher's business outcome.

## Options Considered

### Option 1: Direct method calls between modules

The modules could call each other's internal application services directly. This is easy to write in a monolith and avoids DTO mapping.

However, it couples callers to concrete classes and internal method signatures. A caller could accidentally depend on repository details or bypass business rules. In PayLink, a direct call from Payments into an internal wallet repository would make Payments effectively co-own ledger and hold invariants, which is unacceptable for financial correctness. Direct method calls remain appropriate only when they cross a public contract, not when they reach into internals.

### Option 2: Direct RabbitMQ publishing without an outbox

A payment could save state in PostgreSQL and then publish directly to RabbitMQ. This is simpler to configure, but it creates the classic dual-write problem: the database commit can succeed while the publish fails, or the publish can succeed while the transaction rolls back. Neither outcome can be repaired reliably without extra state.

Because the events announce payment outcomes, losing one would mean a customer might never receive a completion or failure notification. Direct publishing without durable staging is therefore unsuitable for these events.

### Option 3: Synchronous HTTP communication between services

HTTP calls would decouple deployment units and allow independent services. They also add network failure handling, serialization contracts, timeouts, retries, and eventual consistency to workflows that are currently in-process. Splitting the payment workflow into synchronous HTTP services would turn a local coordination problem into a distributed one without a demonstrated scaling need. This option is not adopted now, although the module contracts leave an extraction path open.

### Option 4: In-process events only

The earlier design used module-local observer events. This is lightweight and suitable for handlers that must not affect the publisher's transaction. It does not, however, provide durable delivery across process restarts or independent consumers. Since notification delivery is asynchronous and can fail, the current implementation uses durable integration events instead. Module-local events still exist inside Notifications as the handler-facing shape, but they are not the transport contract.

### Option 5: Integration events with a transactional outbox

The selected approach persists the business change and stages the event in the same database transaction, then delivers the staged message asynchronously. This reduces the dual-write window, allows independent consumers, and keeps retry state durable. It does not eliminate duplicate delivery or consumer-side idempotency requirements.

## Decision

PayLink shall use two complementary communication mechanisms:

1. **Synchronous collaboration through explicit contracts** when the caller needs an immediate result. A module may call another module only through a public port or a documented provider contract. It must not modify another module's internal entities, repositories, or DbContext.
2. **Asynchronous integration events** when a module only needs to announce a fact after the fact has been established. The publisher does not wait for a consumer's response, and consumers may process the event independently.
3. **MassTransit EF Core Bus Outbox with PostgreSQL** to stage integration events with the state change that caused them, and to deliver them to RabbitMQ after persistence.
4. **Consumer idempotency and retry awareness** because an outbox improves publication reliability but does not guarantee exactly-once processing.

## Detailed Rationale

### Synchronous interaction through interfaces

Synchronous calls are appropriate for queries or commands whose result determines the next step of the caller. The payment flow cannot continue safely without knowing the fee, whether the biller service is active and within range, whether fraud allows the payment, or whether a wallet hold was created.

The repository contains several distinct kinds of contracts, and they should not be confused:

- `IWalletOperations` is a **provider-owned capability contract** defined by Accounts and implemented by `WalletService`. Payments calls `PlaceHoldAsync`, `CompleteHoldAsync`, and `ReleaseHoldAsync`, but never writes ledger entries or holds itself.
- `IFeeCalculation` is a **provider-owned capability contract** defined by Fees and implemented by `FeeCalculator`. Payments uses it for the quoted fee and for the agent commission at settlement.
- `IBillerAdapter` and `IBillerAdapterFactory` are **provider-owned contracts** in BillerIntegration. `ElectroCoAdapter`, `AquaCoAdapter`, and `BillerAdapterFactory` implement them. Payments selects an adapter but does not know the biller's wire protocol.
- `IBillerCatalog` and `IFraudAssessment` are **consumer-owned ports** defined in Payments. `BillerCatalogAdapter` in Catalog and `FraudAssessment` in Fraud implement them. This keeps the orchestrator independent of the provider classes while accepting project references from those modules back to Payments.
- `IWalletLocator` is also a Payments-owned port. It expresses that the payment flow needs a wallet id for an account; Accounts owns the underlying account/wallet relationship. A production implementation is still missing.
- `IPaymentStore`, `IPaymentIdempotencyStore`, and `IPaymentRecoveryStore` are **persistence ports**, not cross-module capability contracts. Payments owns the interfaces; `EfPaymentStore` and `EfPaymentIdempotencyStore` in Infrastructure implement them.
- `IEventPublisher` is a **transport abstraction** owned by SharedKernel. It hides MassTransit from the application and is not a business capability of another module.
- `IPaymentQuery` does not exist in the repository. It should not be described as an implemented module contract.

Calling through a public contract is different from directly accessing another module's implementation. For example, Payments calls `IWalletOperations.PlaceHoldAsync`; it does not call `WalletRepository.AddHold`, construct `LedgerEntry` objects, or use `PayLinkDbContext.Set<Hold>()`. This distinction is what preserves Accounts' ownership of hold and ledger rules.

It is also different from publishing an event. A synchronous call asks for a result and the caller handles the outcome before continuing. An integration event says that something has already happened; the publisher does not require a reply and may continue even if a consumer later fails.

### Asynchronous interaction through integration events

The repository contains exactly three transport contracts in `src/PayLink.SharedKernel/Events/PaymentIntegrationEvents.cs`:

- `PaymentProcessingIntegrationEvent`
- `PaymentCompletedIntegrationEvent`
- `PaymentRefundedIntegrationEvent`

They use primitive values rather than domain value objects so the serialized contract remains independent of `Money` conversion. Separate module-local event records in `PaymentEvents.cs` use `Money` and are handled inside Notifications. The two event sets are deliberately distinct.

`PaymentCompletedIntegrationEvent` represents an already completed payment. It is not a command telling Notifications to complete a payment. Payments first transitions the payment to `Completed`, then emits the event. Consumers react independently by dispatching SMS and push notifications. If notification delivery fails, the payment does not revert.

Consumers can evolve independently because they subscribe to stable event records. MassTransit endpoint configuration applies exponential retry with three retries, and a failure after retries produces a `Fault<T>` message; the repository's messaging tests verify this behaviour. Duplicate delivery remains possible, so `InMemoryNotificationRepository.TryAddAsync` uses a `(PaymentId, Template, Channel)` key to suppress duplicate outcomes. A future durable notification store must preserve equivalent idempotency.

Eventual consistency is expected. Immediately after a payment is saved, Notifications may not yet have delivered a message. Reconciliation currently has no event consumer; its controller returns HTTP 503 because no production reconciliation port or report store is registered.

### Transactional outbox decision

A system that writes payment state to PostgreSQL and separately publishes to RabbitMQ faces a dual-write failure. If the database commit succeeds and the publish fails, the payment is completed but no downstream consumer learns about it. If the publish succeeds and the commit fails, consumers may act on an event for a payment that does not exist.

PayLink configures MassTransit's EF Core bus outbox on `PayLinkDbContext`:

- `services.AddDbContext<PayLinkDbContext>(...)` registers the context with the default scoped lifetime.
- `AddEntityFrameworkOutbox<PayLinkDbContext>` configures the outbox.
- `UsePostgres()` selects PostgreSQL-specific outbox behaviour.
- `UseBusOutbox()` connects the EF outbox to `IPublishEndpoint` through the bus outbox.
- `UseEntityFrameworkOutbox<PayLinkDbContext>(context)` is applied on configured endpoints.
- `PayLinkDbContext.OnModelCreating` adds `InboxState`, `OutboxMessage`, and `OutboxState` entities.
- Migrations create and later adjust those outbox tables.

`MassTransitEventPublisher` implements `IEventPublisher` by forwarding `PublishAsync` to `IPublishEndpoint.Publish`. With bus-outbox configuration, the publish operation stages a message in the scoped EF Core context. In the orchestrator's completion path, `PublishEventAsync` is called before `_paymentStore.SaveAsync`. Because both the publisher and `EfPaymentStore` resolve the scoped `PayLinkDbContext`, the payment state and outbox message are intended to be persisted by the subsequent `SaveChangesAsync`.

This coordination has precise limits:

- **Database atomicity is not message delivery.** A committed outbox row is durable, but RabbitMQ delivery happens later through the outbox delivery mechanism.
- **If RabbitMQ is temporarily unavailable after persistence, the staged message remains available for later delivery attempts.** The configured MassTransit 8 approach retries failed outbox delivery on subsequent sweeps; `ConfigureDeliveryRetry` is not used because it is a MassTransit 9 API.
- **The outbox does not guarantee exactly-once consumer processing.** Consumers must tolerate retries and duplicates.
- **Exceptions thrown by `_db.SaveChangesAsync` propagate** from `EfPaymentStore.SaveAsync`; they are not caught by the event publisher.

A critical implementation limitation must be stated clearly. `PaymentOrchestrator.PublishEventAsync` wraps `IEventPublisher.PublishAsync` in `try/catch (Exception)`, logs the failure, and returns without rethrowing. `PaymentRecoveryService.PublishEventAsync` does the same. A unit test, `PayAsync_EventPublicationFailure_DoesNotFailCompletedPayment`, explicitly expects a completed payment even when the publisher throws. Therefore the current code does **not** enforce that a payment with a required event can only be committed if that event was staged successfully. The intended atomicity mechanism exists, but the swallowing catch can permit a committed payment without its integration event.

## Consequences and Trade-offs

### Benefits

- **Reduced coupling.** Callers depend on interfaces or event records, not on concrete internal services.
- **Better publication reliability.** The EF Core outbox coordinates durable staging with database persistence rather than relying on a separate RabbitMQ write.
- **Independent consumers.** Notifications react to facts without participating in the payment transaction.
- **Asynchronous processing.** Slow or failed notification delivery does not block the payment outcome.
- **Retry and fault handling.** MassTransit endpoint retry configuration and consumer tests provide a defined failure path after delivery.
- **Testability.** Ports allow orchestration tests with fakes; infrastructure tests exercise MassTransit publishing and consumers separately.

### Trade-offs

- **More infrastructure and configuration.** Bus, outbox tables, consumers, retry policies, and scoped DbContext behaviour must all be configured correctly.
- **Eventual consistency.** Other capabilities may observe a payment state before a consumer has reacted to its event.
- **Consumer complexity.** Consumers must be idempotent and must handle retries, duplicates, and faults.
- **Harder debugging.** An asynchronous workflow spans database rows, outbox delivery, RabbitMQ, and consumer handlers.
- **Current reliability gap.** Swallowed staging exceptions mean the event is best-effort in some paths despite the outbox configuration.
- **Partial production wiring.** The successful orchestration flow is composed in integration tests, not by the shipped API host.

## Implementation in PayLink

### Synchronous contract usage

| Contract | Actual responsibility and usage | Implementation status |
|---|---|---|
| `IWalletOperations` | Accounts-owned operations for balances, holds, completion, release, and top-up. Payments calls hold operations. | Implemented by `WalletService`; registered in `AccountsModule`. |
| `IFeeCalculation` | Fees-owned quote and commission calculation. Payments uses it before idempotency and during settlement. | Implemented by `FeeCalculator`; registered in `FeesModule`. |
| `IBillerAdapterFactory` / `IBillerAdapter` | BillerIntegration-owned seam for biller protocols. Payments resolves one adapter and calls it once. | Implemented by `BillerAdapterFactory`, `ElectroCoAdapter`, and `AquaCoAdapter`. |
| `IBillerCatalog` | Payments-owned port for the catalog data needed before money moves. | Implemented by `BillerCatalogAdapter` in Catalog; registered by `AddBillerCatalog`. |
| `IFraudAssessment` | Payments-owned port for risk decisions. | Implemented by `FraudAssessment` in Fraud; registered by `AddInfrastructure`. |
| `IWalletLocator` | Payments-owned port resolving the wallet for an account. | No production implementation; test fakes only. |
| `IPaymentStore`, `IPaymentIdempotencyStore`, `IPaymentRecoveryStore` | Payments persistence ports. | Implemented in Infrastructure by `EfPaymentStore` and `EfPaymentIdempotencyStore`. |
| `IEventPublisher` | SharedKernel port used for integration-event staging. | Implemented by `MassTransitEventPublisher`. |
| `IPaymentQuery` | None; no such type exists. | Not applicable. |

`PaymentOrchestrator` holds these contracts rather than concrete services. Its pay flow is: validate, calculate fee, check the idempotency entry, check the catalog for a new key, claim idempotency, run fraud, locate the wallet, place a hold, transition state, call one biller adapter, settle or release, publish an outcome event, and save the final payment. The state machine in `PaymentState` rejects invalid transitions.

`PaymentSettlementService` is shared by normal orchestration and Unknown-payment recovery so both paths calculate commission and complete holds consistently. `PaymentRecoveryService` uses `IPaymentRecoveryStore` to claim due `Unknown` and `Failed` payments and uses the same wallet and event ports to resolve them.

### Integration events and consumers

| Integration contract | Producer | Registered consumer | Consumer effect |
|---|---|---|---|
| `PaymentProcessingIntegrationEvent` | `PaymentOrchestrator.MarkUnknownAsync` and `PaymentRecoveryService` | `PaymentProcessingConsumer` | Maps to `PaymentProcessing` and dispatches a processing message. |
| `PaymentCompletedIntegrationEvent` | `PaymentOrchestrator.CompleteAsync` and successful recovery | `PaymentCompletedConsumer` | Maps to `PaymentCompleted` and dispatches SMS and push. |
| `PaymentRefundedIntegrationEvent` | `PaymentOrchestrator.FailAsync` and recovery refund path | `PaymentRefundedConsumer` | Maps to `PaymentRefunded` and dispatches a failure/refund message. |

All three consumers are registered in `AddInfrastructure` and delegate to `PaymentNotificationHandler`. No other `IConsumer<T>` implementations exist in `src`.

### Successful payment completion flow

```mermaid
sequenceDiagram
    autonumber
    participant API as PayLink.Api
    participant Orchestrator as PaymentOrchestrator
    participant Store as IPaymentStore / EfPaymentStore
    participant Publisher as IEventPublisher / MassTransitEventPublisher
    participant Outbox as EF Core Bus Outbox
    participant DB as PostgreSQL
    participant Rabbit as RabbitMQ
    participant Consumer as PaymentCompletedConsumer
    participant Notify as PaymentNotificationHandler

    Note over API,Orchestrator: Composition caveat - AddPaymentsModule is commented out in Program.cs and the flow is composed in integration tests

    API->>Orchestrator: PayAsync(PaymentCommand)
    Orchestrator->>Store: Save Initiated, FundsHeld and SentToBiller states
    Store->>DB: SaveChanges via scoped PayLinkDbContext
    Orchestrator->>Orchestrator: Biller confirms then TransitionTo(Completed)

    rect rgb(235,245,255)
        Note over Publisher,DB: Intended persistence transaction
        Orchestrator->>Publisher: PublishAsync(PaymentCompletedIntegrationEvent)
        Publisher->>Outbox: IPublishEndpoint.Publish stages OutboxMessage
        Orchestrator->>Store: SaveAsync(payment with Completed state)
        Store->>DB: SaveChanges persists payment state and staged message
    end

    Note over Orchestrator,Publisher: PublishAsync exceptions are logged and swallowed so payment state may still be saved without the event

    Note over Outbox,Rabbit: Later delivery operation outside the payment transaction
    Outbox->>Rabbit: Outbox delivery sends staged message
    Rabbit->>Consumer: Deliver PaymentCompletedIntegrationEvent
    Consumer->>Notify: Handle PaymentCompleted
    Notify->>Notify: Dispatch SMS and push
```

The diagram separates the persistence transaction from later outbox delivery. The blue rectangle is the intended staging and save sequence. The delivery to RabbitMQ is explicitly outside that transaction.

### Wiring and verification status

- `AddInfrastructure` registers the DbContext, stores, publisher, bus, outbox, consumers, recovery sweep, and notification retry sweep.
- `Program.cs` registers Accounts, Fees, Catalog, and BillerIntegration, but not Payments or Reconciliation.
- `PaymentIntegrationFixture` composes real infrastructure and Accounts with explicit fakes for unfinished dependencies, demonstrating the flow in tests.
- `PaymentEventMessagingTests` verifies that `MassTransitEventPublisher` publishes all three contracts, that consumers dispatch and deduplicate notifications, and that a failing consumer is retried and produces a `Fault<T>`.
- No repository test directly asserts that a completed payment creates an `OutboxMessage` row; outbox staging is inferred from configuration, call order, scoped lifetimes, and MassTransit behaviour.
- The biller adapter result is not copied into `Payment.BillerReference`; `PaymentOrchestrator.GetReference` and `PaymentRecoveryService.GetReference` therefore use `payment.Id.ToString("N")` in event contracts.
- The swallowing catch and its expected behaviour are verified in `PaymentOrchestratorTests.PayAsync_EventPublicationFailure_DoesNotFailCompletedPayment`.

## Relevant Code Locations

- `src/PayLink.SharedKernel/Events/IEventPublisher.cs` — publication port.
- `src/PayLink.SharedKernel/Events/PaymentIntegrationEvents.cs` — all three transport contracts.
- `src/PayLink.SharedKernel/Events/PaymentEvents.cs` — module-local notification event shapes.
- `src/PayLink.Infrastructure/Events/MassTransitEventPublisher.cs` — `IPublishEndpoint` adapter.
- `src/PayLink.Infrastructure/Events/PaymentNotificationConsumers.cs` — all registered consumers.
- `src/PayLink.Notifications/PaymentNotificationHandler.cs` — notification handler.
- `src/PayLink.Infrastructure/DependencyInjection.cs` — scoped DbContext, `IEventPublisher`, MassTransit, `AddEntityFrameworkOutbox<PayLinkDbContext>`, `UseBusOutbox()`, endpoint outbox, RabbitMQ host, and retry policy.
- `src/PayLink.Infrastructure/Persistence/PayLinkDbContext.cs` — inbox and outbox entity registration.
- `src/PayLink.Infrastructure/Migrations/20261216231040_AddMassTransitOutbox.cs` — outbox table creation.
- `src/PayLink.Infrastructure/Migrations/20261217152730_AlignMassTransitOutboxForV8.cs` — MassTransit 8 alignment.
- `src/PayLink.Payments/PaymentOrchestrator.cs` — synchronous ports, event publication, state saves, and the swallowing `PublishEventAsync` catch.
- `src/PayLink.Payments/PaymentRecoveryService.cs` — recovery-side port usage and the equivalent publication catch.
- `src/PayLink.Infrastructure/Repositories/EfPaymentStore.cs` — `SaveChangesAsync` behaviour.
- `src/PayLink.Infrastructure/Repositories/EfPaymentIdempotencyStore.cs` — atomic idempotency claim.
- `src/PayLink.Payments/IWalletLocator.cs`, `IBillerCatalog.cs`, and `IFraudAssessment.cs` — consumer-owned ports.
- `src/PayLink.Accounts/IWalletOperations.cs`, `src/PayLink.Fees/interfaces/IFeeCalculation.cs`, and `src/PayLink.BillerIntegration/IBillerAdapter.cs` — provider-owned contracts.
- `tests/PayLink.Infrastructure.Tests/PaymentEventMessagingTests.cs` — publisher, consumer, deduplication, retry, and fault tests.
- `tests/PayLink.Payments.Tests/PaymentOrchestratorTests.cs` — event-publication-failure expectation.
- `tests/PayLink.Api.IntegrationTests/PaymentIntegrationFixture.cs` — test-only production-like composition.

## Related ADRs

- [ADR-001: Architecture and Design Style](./ADR-001-architecture-and-design-style.md) — establishes the Modular Monolith and Ports & Adapters model in which these contracts and ports exist.
- [ADR-003: Data Ownership and Persistence Boundaries](./ADR-003-data-ownership.md) — defines which module owns the data changed through these contracts and reported by these events.
