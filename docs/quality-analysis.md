# PayLink Architecture Quality Analysis

**Chosen architecture:** A modular monolith with Hexagonal Architecture (Ports and Adapters) inside modules. Modules use explicit synchronous contracts for immediate results and asynchronous integration events for facts already established. PostgreSQL is shared, with logical module data ownership; MassTransit, RabbitMQ, and the EF Core Bus Outbox support asynchronous delivery.

## Introduction

This one-page analysis follows `docs/adr/ADR-001-architecture-and-design-style.md`, `ADR-002-module-communication.md`, and `ADR-003-data-ownership.md`. It distinguishes accepted structure from partial implementation: ADR-001 is accepted, while ADR-002 and ADR-003 are partially implemented in messaging reliability and data ownership. No benchmarks or uptime measurements exist, so findings are qualitative.

## Performance

**Strengths.** `PaymentOrchestrator` calls `IFeeCalculation`, `IBillerCatalog`, `IFraudAssessment`, `IWalletOperations`, `IBillerAdapterFactory`, and `IPaymentStore` in one process, avoiding network hops, serialization, and service discovery between capabilities. A shared PostgreSQL database avoids distributed transaction coordination: `EfPaymentIdempotencyStore` uses the `(AccountId, Key)` primary key, and `WalletService` uses `Wallet.Version`, hold-status concurrency tokens, and three-attempt retry loops. Notification work is asynchronous: `MassTransitEventPublisher` stages integration events for `PaymentCompletedConsumer`, `PaymentProcessingConsumer`, and `PaymentRefundedConsumer`, which act later through `PaymentNotificationHandler`.

**Trade-offs and limitations.** The single process shares CPU and memory, and payment, wallet, audit, and outbox writes share one database. The pay request remains synchronous and includes an external biller `HttpClient` call; `BillerIntegrationModule.cs` configures timeouts, and `PaymentOrchestrator` does not retry the call itself. Row locking in `EfPaymentStore.TryClaimForRecoveryAsync`, wallet retries, and the message retry policy can add contention or processing delay. Asynchronous delivery creates eventual consistency. No quantitative performance claim is made.

**Evidence.** `PayLink.slnx`, `src/PayLink.Api/Program.cs` (one API host), `docker-compose.yml` (one `api`, `db`, and `rabbitmq`), `DependencyInjection.cs`, `BillerIntegrationModule.cs`, and `PaymentEventMessagingTests`.

## Availability

**Strengths.** One API deployment is simpler to operate than independently deployed services. `docker-compose.yml` gives `db` and `rabbitmq` health checks, makes `api` depend on healthy services, and uses `pgdata` and `rabbitmqdata` volumes. `DependencyInjection.cs` configures the EF Core Bus Outbox on `PayLinkDbContext` with `UsePostgres()` and `UseBusOutbox()`, so business state and staged messages are intended to persist together. RabbitMQ decouples consumers; failing consumers are retried and then faulted, as `PaymentEventMessagingTests` verifies. `PaymentRecoveryHostedService` periodically invokes `PaymentRecoveryService`; its durable lease/claim flow uses `IPaymentRecoveryStore`, `EfPaymentStore.TryClaimForRecoveryAsync`, `SELECT ... FOR UPDATE`, and `RecoveryClaimToken` to re-query the biller and complete or release holds. `PaymentRecoveryTests` covers success, refusal, timeout, retry, and ownership loss.

**Trade-offs and limitations.** This is not high availability: no replicas, database replicas, broker cluster, automatic failover, or zero-downtime deployment is configured. PostgreSQL or application failure stops payment operations. RabbitMQ unavailability delays staged delivery, but `PublishEventAsync` in `PaymentOrchestrator` and `PaymentRecoveryService` catches publication exceptions, so an event can still be missed. An unavailable biller leaves the payment `Unknown` with its hold retained for recovery; a persistently failing consumer is retried and faulted. Notifications use in-memory adapters, and Reconciliation endpoints return HTTP 503. High availability would require additional infrastructure and configuration.

**Evidence.** `DependencyInjection.cs`, `PayLinkDbContext.cs`, `PaymentOrchestrator.cs`, `PaymentRecoveryService.cs`, `PaymentRecoveryHostedService.cs`, `ReconciliationController.cs`, and recovery/messaging tests.

## Modifiability

**Strengths.** Accounts, Payments, Catalog, BillerIntegration, Fees, Fraud, Notifications, and Reconciliation are separate projects. Ports such as `IWalletOperations`, `IFeeCalculation`, `IBillerAdapter`, `IBillerAdapterFactory`, `IPaymentStore`, and `IEventPublisher` keep domain logic independent of EF Core, PostgreSQL, MassTransit, and HTTP clients; adapters such as `EfPaymentStore`, `MassTransitEventPublisher`, and `ElectroCoAdapter` implement those seams. A new biller can be added as an `IBillerAdapter`, registered in `AddBillerIntegration`, configured under `Billers:{biller}`, and exposed through catalog configuration. A new consumer can implement `IConsumer<TEvent>` and be registered with `bus.AddConsumer<T>()`. Logical ownership and `WalletService` as the sole production writer of wallet state limit unintended cross-module writes; ports also allow fakes in orchestration and recovery tests.

**Trade-offs and limitations.** Boundaries are conventions, not physical isolation: one `PayLinkDbContext`, assembly-wide EF mapping, and cross-module reads by `EfFraudActivityStore` and `AccountRecipientDirectory` weaken ownership. Consumer-owned ports such as `IBillerCatalog` and `IFraudAssessment` create cross-project references; shared contracts and `SharedKernel` events require coordinated changes. A single deployment unit means all modules are redeployed together. `AddPaymentsModule` is commented out, no production `IWalletLocator` exists, catalog loads once from configuration, and Notifications and Reconciliation lack durable production stores.

**Evidence.** Project files in `src/`, module registration in `Program.cs` and `DependencyInjection.cs`, `CatalogRegistration.cs`, `BillerIntegrationModule.cs`, `PaymentNotificationConsumers.cs`, `PaymentNotificationHandler.cs`, and the ADRs.

## Conclusion

The architecture is reasonable for PayLink: it gives clear capability boundaries and replaceable technology seams without distributed-system complexity. It supports qualitative performance and availability benefits through in-process collaboration, shared persistence, outbox staging, and payment recovery, but it does not claim measured performance, high availability, or exactly-once delivery. Remaining gaps are shared infrastructure, partial wiring, and non-durable development stores.
