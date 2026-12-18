# Quality analysis: performance, availability, modifiability

Applies to ADR-0001 to ADR-0004: a hexagonal modular monolith, one PostgreSQL database, ports plus events between modules, and a RabbitMQ broker for Notifications and Reconciliation.

**Evidence status:** claims below distinguish implemented behavior and passing tests from future targets. No load or uptime measurement exists in the repository; throughput and latency values must not be presented as measured results.

## 1. Performance

**Brief target.** The requirement is to sustain 100 payments/s for 60 seconds. This is a target, not a measured result.

**Verified implementation characteristics**

- `PaymentOrchestrator` performs the payment workflow in one process: idempotency lookup, catalog and fraud checks, fee calculation, wallet hold, the biller HTTP call, and settlement.
- The biller call is awaited asynchronously and uses a 10-second `PaymentProcessingOptions.BillerTimeout`. The orchestrator makes one biller attempt; timeout or communication uncertainty is recorded as `Unknown`, and recovery performs the later re-query.
- Wallet hold, release, and final-charge operations are retried up to three times after optimistic-concurrency or unique-hold races.
- Wallet balances are calculated from ledger entries rather than overwritten directly.
- Notification delivery is outside the payment orchestration path after ADR-0004, through RabbitMQ consumers and the EF Core bus outbox.

**Verified concurrency evidence**

- `PayLink.Infrastructure.Tests.WalletConcurrencyTests.PlaceHold_TwoAtOnce_OnlyOneSucceedsAndBalanceNeverGoesNegative` runs 20 concurrent PostgreSQL scenarios and asserts one success, one insufficient-funds result, a 40 EGP available balance, and a 60 EGP held balance.
- `ReleaseAndComplete_AtOnce_OnlyOneSucceeds` verifies that release and completion cannot both write a closing ledger entry.
- Payment integration tests verify that timeout marks a payment `Unknown` and preserves the wallet hold.

**Not measured**

The repository does not contain a k6/NBomber run or recorded p50, p95, p99, throughput, database CPU, or error-rate result. The mock biller delays and Docker biller deployment are configurable, but no benchmark evidence establishes 100 payments/s or a 60-second sustained run.

**To add a valid performance claim**

Run the real Compose deployment with many independent wallets, fixed mock-biller behavior, and 100 requests/s for 60 seconds. Record p50/p95/p99 latency, throughput, error rate, PostgreSQL CPU, and RabbitMQ/API resource usage. Report the exact environment, seed data, biller delay, and test command.

## 2. Availability

**Verified failure behavior**

- A missing or exceptional biller result is treated as `Unknown`, while the wallet hold is kept. The orchestrator does not retry the original biller call inside the request.
- `PaymentRecoverySchedule` re-queries due payments at cumulative offsets of 1, 5, and 15 minutes. A 2-minute recovery lease protects an active re-query, and the 30-second default sweep batch has a 50-payment limit.
- Failed hold release is retried separately, up to five attempts with a 1-minute retry delay; the payment remains in `Failed` for manual intervention after the limit.
- Idempotency stores, payment state, wallet holds, audit records, and EF Core bus-outbox records are persisted in PostgreSQL.
- PostgreSQL and RabbitMQ each have a Docker health check. PostgreSQL and RabbitMQ data use named volumes.
- MassTransit endpoints use a three-attempt exponential retry policy. Notification attempts have a maximum of three retries and a one-minute default retry interval.
- Notification delivery deduplicates by payment, template, and channel; the messaging tests verify duplicate outcomes do not add duplicate notifications.

**Verified test evidence**

- `PaymentRecoveryTests` cover confirmed success/refusal, timeout, communication error, ownership loss, save failure, and repeated release failure.
- `PaymentEventMessagingTests` verify all four outcome contracts, consumer delivery, duplicate handling, and retry/fault behavior.
- `PaymentOrchestratorPostgresTests.BillerTimeout_MarksPaymentUnknown_AndKeepsHoldReserved` verifies the uncertainty path against PostgreSQL.

**Verified availability limits**

- Docker Compose defines one API container and no API or PostgreSQL replica. It has no deployment restart policy or automatic database failover.
- PostgreSQL is a single point of failure for payment operations.
- RabbitMQ is unavailable to notification/reconciliation consumers until the broker returns, although payment state and the outbox can still be stored in PostgreSQL.
- The monolith is one process and one failure domain. A severe defect in any loaded module can affect the API host.
- `AddPaymentsModule(...)` is currently commented out in `src/PayLink.Api/Program.cs`, so the full payment orchestration path is not wired into the shipped API host in this state.
- Fee runtime updates and notifications are not all durable, and Reconciliation production persistence/adapters remain incomplete.

## 3. Modifiability

**Verified extension seams**

- Payments, Accounts, Catalog, BillerIntegration, Fees, Fraud, Notifications, and Reconciliation are separate projects. The API host and Infrastructure contain the composition adapters.
- `IBillerAdapter` and `IBillerAdapterFactory` separate payment orchestration from biller protocols. `NewBillerIntegrationTests` adds a `FiberNetAdapter` and verifies it is created by the factory without replacing ElectroCo, AquaCo, or TopUpNet adapters.
- A biller adapter maps external fields and protocol results inside BillerIntegration. Payments receives `BillInquiryResult` and `BillerPaymentResult` contracts rather than biller-specific HTTP models.
- `IFeeStrategy` and `INotificationSender` are replaceable interfaces, with fixed, percentage, tiered, and promotion fee implementations in the fee module.
- EF Core, PostgreSQL, Npgsql, and MassTransit dependencies are concentrated in Infrastructure; domain/application projects do not reference those infrastructure technologies.

**Verified boundary and test evidence**

- Project references enforce the repository's project dependency graph at compile time.
- `BillerIntegrationModuleTests` and `NewBillerIntegrationTests` verify adapter registration and factory selection.
- Orchestrator unit tests verify idempotency, hold/completion behavior, biller outcomes, fraud, fees, and event publication through interfaces rather than infrastructure.

**Implementation compromises**

- The single `PayLinkDbContext` applies all module mappings and is the physical owner of most persisted tables. Logical ownership is not full database isolation.
- Catalog is configuration-backed, runtime fee updates are not durable across restart, and notification/reconciliation persistence is incomplete.
- Consumer-owned ports create cross-module references; this is practical but weaker than physically enforced module isolation.
- One shared deployment unit means changing or extracting a module does not provide independent deployment or scaling today.

## Trade-offs accepted

| We chose                                    | We gave up                                              |
| ------------------------------------------- | ------------------------------------------------------- |
| One database and process                    | Independent scaling and database/module fault isolation |
| One biller timeout and recovery worker      | Faster resolution of an uncertain biller outcome        |
| Durable outbox and persisted recovery state | Additional infrastructure, migrations, and operations   |
