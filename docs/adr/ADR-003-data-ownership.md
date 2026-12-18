# ADR-003: Data Ownership and Persistence Boundaries

## Status

Partially Implemented.

Logical ownership is implemented for the main financial aggregates: Accounts owns wallet data and Payments owns payment data, with module-defined persistence contracts implemented by `PayLink.Infrastructure`. The system does **not** use separate physical databases or schemas; all entities are mapped by one `PayLinkDbContext` into one PostgreSQL database and the default schema. Several modules also keep configuration or in-memory state instead of durable module stores, and some Infrastructure adapters read across module boundaries. Those limitations are recorded in this ADR.

## Date

2026-12-18

## Context

PayLink's business capabilities need different kinds of state:

- Accounts must own accounts, wallets, ledger entries, holds, and top-ups. Balances are derived from the ledger rather than stored as a mutable balance column.
- Payments must own payment lifecycle state, amounts, idempotency claims, and recovery lease fields.
- Catalog and Fees obtain their rules from configuration.
- Fraud evaluates account and payment activity but currently stores no assessment records.
- Notifications creates notification records and delivery attempts but currently stores them in memory.
- Reconciliation has domain models and an in-memory repository, but no production persistence path.
- Messaging needs durable inbox and outbox state so integration events survive process restarts.

The current repository has one `PayLinkDbContext`, one PostgreSQL connection string named `PayLink`, and one default schema. The context adds MassTransit's `InboxState`, `OutboxMessage`, and `OutboxState` entities and then applies every EF Core configuration from the Infrastructure assembly with `ApplyConfigurationsFromAssembly`. There are no `DbSet` properties; repositories use `_db.Set<T>()`. No migration or entity configuration assigns a non-default schema. The physical model is therefore shared, even where the logical responsibility is clear.

Earlier design material in `docs/design/` describes a larger table inventory, including biller, fee, fraud rule, notification, and reconciliation tables. Those tables are not present in the current migrations or model snapshot. This ADR follows the repository source as the authority.

## Problem Being Addressed

The team needed to decide who owns PayLink's state and who is allowed to change it. Without an explicit answer, the shared DbContext makes every entity effectively available to every Infrastructure repository. That would allow a Payments adapter to edit ledger rows or a notification adapter to update payment state, bypassing the module that owns the relevant invariant.

The decision must address four questions:

1. Which module owns each aggregate and its persistence contract?
2. Which components may write that data, and through what interface?
3. Is ownership physical, through separate databases or schemas, or logical, through contracts and code structure?
4. How should the team treat data that is currently configuration-backed, in-memory, or read from another module's tables?

The answer must preserve financial invariants while remaining realistic about the current monolith and the project's operational capacity.

## Options Considered

### Option 1: Database per module

Each module could own a private database and expose only ports or APIs to other modules. This gives the strongest physical isolation and makes accidental cross-module writes difficult.

The costs are high for the current project: distributed transactions, separate deployment and migration pipelines, cross-database queries, and much more complex local setup. The payment flow would need coordinated state across Payments, Accounts, Catalog, Fees, Fraud, and Notifications. This option is not adopted now, although a future microservice split could revisit it.

### Option 2: Schema per module in one database

A single PostgreSQL database could contain a schema per module, with each module using a separate `DbContext` restricted to its schema. This would reduce deployment complexity while giving clearer database-level ownership.

The repository does not implement this. All current tables are in the default schema, migrations do not specify schemas, and `PayLinkDbContext` applies all configurations together. Introducing schema separation would require changing the context, every configuration, every migration strategy, and adapters that currently read across tables. It remains a plausible future hardening step, not the current decision.

### Option 3: One shared database with no explicit ownership

All modules could freely use the shared DbContext and modify any table. This is the simplest implementation and is already technically possible because every Infrastructure repository can call `_db.Set<T>()` for any mapped entity.

This option is rejected as a design rule. It would put ledger invariants, payment transitions, and idempotency rules at risk. The fact that the code currently permits such access is a compromise to be controlled, not a desired ownership model.

### Option 4: One shared database with logical ownership through module contracts

The modules retain one physical database, but each business module owns its domain types, invariants, and persistence interfaces. Infrastructure implements those interfaces and holds the EF Core mappings. Other modules interact through public contracts rather than through another module's entity types or repository implementations.

This option matches the Modular Monolith decision in [ADR-001](./ADR-001-architecture-and-design-style.md). It keeps local development and transactional persistence simple while making ownership explicit in code. Its weakness is that ownership is enforced by conventions and code review rather than by database boundaries. The team accepts this trade-off for the current stage.

### Option 5: Replicate read models for every consumer

Fraud, Notifications, and Reconciliation could each maintain private copies of the payment and account data they need. This would remove direct cross-module reads and allow independent evolution.

It would also introduce projection infrastructure, consistency lag, and reconciliation between copies. The current system has only a few such reads, so the complexity is not justified yet. The team prefers explicit, documented read adapters until a stronger isolation requirement appears.

## Decision

PayLink adopts **logical data ownership over a shared physical database**.

1. Each business module owns its domain state, invariants, and persistence contracts.
2. `PayLink.Infrastructure` owns the concrete EF Core mappings, repository implementations, migrations, and MassTransit inbox/outbox mappings. It implements module-owned contracts; it is not an owner of business rules.
3. For the current phase, all persisted business data and messaging state live in one PostgreSQL database, one `PayLinkDbContext`, and the default schema. Separate databases or schemas are not implemented.
4. A module must not write another module's tables directly. Cross-module writes go through the owning module's public contract. Cross-module reads should also go through a documented port; current direct SQL/EF reads are recorded as compromises.
5. Catalog and Fees are configuration-backed rather than database-backed. Fraud and Notifications use in-memory runtime state in addition to reading other modules' persisted data. Reconciliation is domain/in-memory only and has no production persistence path.
6. The MassTransit inbox and outbox tables are Infrastructure-owned messaging state, not business aggregates.
7. Audit events are cross-cutting in type but are currently written only by Accounts' `WalletService`; this de facto coupling is documented rather than described as cleanly independent ownership.

## Detailed Rationale

### Logical ownership fits the current monolith

The main financial workflow benefits from being able to save related state in one database. Payments saves payment transitions through `IPaymentStore`; Accounts saves holds and ledger entries through `IWalletRepository`; both use the same scoped `PayLinkDbContext`. This avoids adding a distributed coordination protocol inside a single application.

The ownership boundary is expressed through contracts and types instead. Accounts' `Wallet` and `Hold` are internal to the Accounts assembly, and its writes are performed by `WalletService`. Payments' `PaymentState` controls valid transitions, and payment writes are performed by `IPaymentStore`. Infrastructure adapters can persist these objects but do not decide the business rules.

This arrangement is weaker than physical isolation because any Infrastructure repository can technically access any mapped entity. It is nevertheless appropriate while the modules are deployed together and the team is still stabilizing the financial rules.

### Ownership matrix

| Logical owner | Business data owned | Current physical representation | Writer / persistence contract | Status |
|---|---|---|---|---|
| Accounts | `Account`, `Wallet`, `LedgerEntry`, `Hold`, `TopUp`; wallet balances derived from ledger | Tables `accounts`, `wallets`, `ledger_entries`, `holds`, `topups`; system account/wallet seeded by migration | `WalletService` is the production writer; internal `IWalletRepository` is implemented by `WalletRepository`; public `IWalletOperations` exposes wallet behaviour | Persisted and implemented, but `Account` rows are not created by production application code |
| Payments | `Payment`, `PaymentIdempotency`, lifecycle state, recovery lease fields | Tables `payments`, `payment_idempotency`; recovery columns added by migration | `IPaymentStore`, `IPaymentIdempotencyStore`, and `IPaymentRecoveryStore`, implemented by `EfPaymentStore` and `EfPaymentIdempotencyStore` | Persisted and implemented; production orchestration wiring is still missing |
| Catalog | `Biller`, `BillerService`, `RequiredField` | No table; `BillerCatalog` singleton built from `Catalog` configuration at startup | `BillerCatalogAdapter` implements Payments-owned `IBillerCatalog` | Configuration-backed, not durable; no admin store |
| BillerIntegration | Biller adapter behaviour and external protocol contracts | No domain table; typed `HttpClient` adapters | `IBillerAdapter`, `IBillerAdapterFactory`, `ElectroCoAdapter`, `AquaCoAdapter` | Implemented; no persisted biller/callback data |
| Fees | Fee rules, strategies, commission rate | No fee-rule table; configuration plus in-memory runtime overlay | `FeeCalculator` and `ConfiguredFeeStrategyResolver`; `ConfiguredFeeConfigurationStore` updates an in-memory overlay | Calculation persisted only as outputs in `payments` and `ledger_entries`; admin changes are lost on restart |
| Fraud | Assessment rules, runtime attempts, temporary blocks | No assessment/rule table; `FraudRuntimeState` singleton and configuration-backed limits | `FraudAssessment` implements Payments-owned `IFraudAssessment`; `EfFraudActivityStore` reads `accounts` and `payments` | Evaluation implemented; no durable assessment record; cross-module reads |
| Notifications | `Notification`, `NotificationAttempt`, dispatch outcomes | No notification table; singleton `InMemoryNotificationRepository` | `NotificationService` and `PaymentNotificationHandler`; recipients read from `accounts` | In-memory development implementation; records lost on restart |
| Reconciliation | `SettlementFile`, `ReconciliationRun`, `ReconciliationItem`, `SettlementRecord` | No table; `InMemoryReconciliationRepository` | `ReconciliationService`; no production `IReconciliationRepository` or `IPaymentReconciliationPort` registration | Domain implemented; API returns HTTP 503 |
| SharedKernel / cross-cutting | `Money`, event contracts, `AuditEvent`, `IAuditLogger` | `audit_events` table plus MassTransit inbox/outbox tables | `EfAuditLogger` stages audit rows; production writer is Accounts' `WalletService`; messaging tables are managed by MassTransit | Audit type is shared but de facto coupled to Accounts; outbox/inbox are Infrastructure-owned |

### Why Accounts and Payments ownership is clear

Accounts owns the largest persisted surface. `WalletService` is the only production component that creates holds, posts ledger entries, creates top-ups, and increments `Wallet.Version`. It calls `IWalletRepository.TrySaveAsync`, which retries on concurrency conflicts and Npgsql unique violations. Balances are computed by `BalanceCalculator` from `ledger_entries`, so there is no stored balance that could drift independently of the ledger.

Payments owns `payments` and `payment_idempotency`. `PaymentIdempotencyService` creates a SHA-256 fingerprint of the canonical request fields, and `EfPaymentIdempotencyStore.TryStartAsync` relies on the composite key `(AccountId, Key)` to ensure that only one concurrent caller can claim a request. `PaymentConfiguration` persists the private `PaymentState` through a field mapped to the `Status` column, while the public `Status` property is ignored. Recovery fields and `RecoveryClaimToken` support durable lease handling.

Neither module writes the other's tables directly. Payments asks `IWalletOperations` to place, release, or complete a hold. Accounts never constructs a `Payment` or modifies `payments`. That is the core ownership rule working as intended.

### Configuration and in-memory state are not durable ownership

Catalog data is loaded once by `CatalogConfiguration.Load` from `appsettings.json` and registered as a singleton. Fee rules are read from configuration by `ConfiguredFeeStrategyResolver`, which supports reload. The admin fee store writes to a `RuntimeFeeConfigurationProvider` overlay and calls `IConfigurationRoot.Reload()`, but writes nothing to the database or disk. Fraud limits are changed in memory through `PaymentLimitConfigurationStore`. Notifications and Reconciliation use `ConcurrentDictionary`-based repositories.

These mechanisms are valid development adapters, but they do not provide durable module-owned databases. Restarting the application loses runtime admin fee changes, fraud-limit changes, notifications, and reconciliation reports. This ADR distinguishes "the module owns the concept" from "the module has a durable store".

### Cross-module reads and other compromises

Some Infrastructure adapters read another module's persisted data rather than calling a provider-owned query port:

- `EfFraudActivityStore` queries `Account` and `Payment` through the shared context to build fraud snapshots.
- `AccountRecipientDirectory` queries `Account` to find phone number and email for notifications.
- `WalletRepository` reads `Account` for system-wallet lookup and account role/status checks.

These reads are acceptable as explicit, read-only seams for now, but they are weaker than a contract-owned read model. They also rely on Infrastructure visibility into internal domain types.

Referential integrity across aggregates is incomplete. `holds.PaymentId`, `ledger_entries.PaymentId`, `ledger_entries.RefundRequestId`, and several `payments` identifier columns are indexed or plain columns, not foreign keys. Cross-module consistency therefore depends on application logic, unique constraints, and concurrency tokens rather than database-enforced relationships.

Other implementation limits matter to ownership:

- `20261217130456_HoldStatusConcurrency.cs` has empty `Up()` and `Down()` methods; `Hold.Status` and `Wallet.Version` concurrency are EF-model-only optimistic tokens.
- `WalletRepository.TrySaveAsync` calls `ChangeTracker.Clear()` after a conflict, which can discard unrelated staged `AuditEvent` rows in the same scoped context.
- `CompleteHoldAsync` posts several ledger rows in one `SaveChangesAsync`, but there is no explicit transaction spanning a wallet save and a payment save.
- Migration `20261217190350_AddPaymentRecovery` backfills `payments` using a subquery over Accounts' `holds` table, and `20261217131142_SeedSystemWallet` seeds Accounts/Wallet rows.
- Audit events are conceptually cross-cutting, but the only production writer is `WalletService`, and `audit_events.ActorAccountId` has a foreign key into `accounts`. Older design material attributing audit ownership to Payment Processing is inaccurate.

These facts are compromises in the current implementation. They are not additional capabilities to emulate.

## Consequences and Trade-offs

### Positive consequences

- **One database for the monolith.** Local setup, migrations, backups, and transactional persistence remain straightforward.
- **Clear write ownership for financial aggregates.** Accounts controls holds and ledger entries; Payments controls payment state and idempotency.
- **Invariants stay close to the owning module.** `PaymentState`, `BalanceCalculator`, `WalletService`, and `PaymentIdempotencyService` enforce rules before an adapter saves data.
- **Replaceable persistence adapters.** Module-owned interfaces keep EF Core implementations outside domain/application projects.
- **Honest durability model.** Configuration-backed and in-memory data are identified as such instead of being described as persisted module databases.
- **Future separation remains possible.** Existing contracts provide seams if a module later needs its own schema or database.

### Trade-offs and current compromises

- **No physical isolation.** A single context and default schema allow any Infrastructure repository to access any mapped entity.
- **Ownership depends on discipline.** Code review and project structure must prevent cross-module writes.
- **No schema-per-module.** Database privileges and schema names cannot currently express module boundaries.
- **Partial referential integrity.** Several cross-module identifiers are not foreign keys.
- **Mixed adapter ownership.** The module owns the interface, but Infrastructure owns the EF implementation, mappings, and migrations.
- **Cross-module reads bypass pure port ownership.** Fraud, Notifications, and wallet adapter code read other modules' tables directly through the shared context.
- **Unfinished durable stores.** Catalog, Fees, Fraud, Notifications, and Reconciliation lack the persistent stores shown in early design diagrams.
- **Audit ownership is ambiguous.** The type is in SharedKernel, the writer is Accounts, and the FK targets Accounts.
- **Migration ownership is centralized.** Infrastructure migrations can contain DML that touches more than one logical module.
- **Not all data survives restart.** Runtime fee updates, fraud limits, notifications, and reconciliation reports are volatile.

## Implementation in PayLink

### Persistence architecture

`src/PayLink.Infrastructure/Persistence/PayLinkDbContext.cs` is the only `DbContext` in the repository. It calls `AddInboxStateEntity()`, `AddOutboxMessageEntity()`, and `AddOutboxStateEntity()`, then applies all module mappings from the Infrastructure assembly. `MoneyConverter` converts the SharedKernel `Money` value object to `decimal` globally. `src/PayLink.Infrastructure/DependencyInjection.cs` registers the context with `AddDbContext<PayLinkDbContext>`, using the default scoped lifetime and the `ConnectionStrings:PayLink` connection string from `src/PayLink.Api/appsettings.json`.

Migrations are centralized under `src/PayLink.Infrastructure/Migrations/`. The persisted business tables are `accounts`, `wallets`, `ledger_entries`, `holds`, `topups`, `payments`, `payment_idempotency`, and `audit_events`. MassTransit adds `InboxState`, `OutboxMessage`, and `OutboxState`. No table exists for the design-document entities `PaymentStatusHistory`, `RefundRequest`, `Biller`, `BillerService`, `RequiredField`, `BillerIntegration`, `BillerCallback`, `FeeRule`, `Promotion`, `Commission`, `FraudRule`, `FraudAssessment`, `ConfigSetting`, `Notification`, `SettlementFile`, `ReconciliationRun`, or `ReconciliationItem`.

### Accounts implementation

- Domain: `src/PayLink.Accounts/Account.cs`, `Wallet.cs`, `LedgerEntry.cs`, `Hold.cs`, `TopUp.cs`, `TopUpMethod.cs`, `LedgerEntryType.cs`, `BalanceEffect.cs`, and `BalanceCalculator.cs`.
- Contracts: `src/PayLink.Accounts/IWalletOperations.cs` is the public capability contract. `src/PayLink.Accounts/IWalletRepository.cs` is the internal persistence contract.
- Application writer: `src/PayLink.Accounts/WalletService.cs` performs all wallet writes and calls `Audit(...)` for hold and top-up events.
- Adapter: `src/PayLink.Infrastructure/Repositories/WalletRepository.cs` implements `IWalletRepository` against the shared context.
- Mappings: `AccountConfiguration.cs`, `WalletConfiguration.cs`, `LedgerEntryConfiguration.cs`, `HoldConfiguration.cs`, and `TopUpConfiguration.cs` in `src/PayLink.Infrastructure/EntityConfigurations/`.
- Accounts data is also seeded by `20261217131142_SeedSystemWallet.cs`; production API code has no Accounts controller that creates accounts.

### Payments implementation

- Domain: `src/PayLink.Payments/Payment.cs`, `PaymentIdempotency.cs`, `PaymentState.cs`, and `PaymentStatus.cs`.
- Contracts: `IPaymentStore.cs`, `IPaymentIdempotencyStore.cs`, and `IPaymentRecoveryStore.cs`.
- Adapters: `src/PayLink.Infrastructure/Repositories/EfPaymentStore.cs` implements both `IPaymentStore` and `IPaymentRecoveryStore`; `EfPaymentIdempotencyStore.cs` implements `IPaymentIdempotencyStore`.
- Application: `PaymentOrchestrator.cs`, `PaymentIdempotencyService.cs`, `PaymentSettlement.cs`, and `PaymentRecoveryService.cs` own the use cases.
- Mappings: `PaymentConfiguration.cs` and `PaymentIdempotencyConfiguration.cs` in `src/PayLink.Infrastructure/EntityConfigurations/`.
- `Program.cs` currently leaves `AddPaymentsModule` commented out, and there is no production `IWalletLocator`, so the orchestration is demonstrated in tests rather than reachable through the shipped API.

### Other modules and cross-cutting data

- Catalog models are in `src/PayLink.Catalog/CatalogModels.cs`; the singleton is `src/PayLink.Catalog/BillerCatalog.cs`; the configuration loader is `src/PayLink.Infrastructure/Billers/CatalogConfiguration.cs`.
- BillerIntegration contains `IBillerAdapter.cs`, `IBillerAdapterFactory.cs`, `BillerAdapterFactory.cs`, `ElectroCoAdapter.cs`, and `AquaCoAdapter.cs`; it has no EF mapping.
- Fees contains `FeeCalculator.cs`, strategies under `src/PayLink.Fees/`, `ConfiguredFeeStrategyResolver.cs`, and `ConfiguredFeeConfigurationStore.cs`; fee rules are not tables.
- Fraud contains `FraudAssessment.cs`, `FraudRuntimeState.cs`, `IFraudActivityStore.cs`, and `PaymentLimitConfigurationStore.cs`; `EfFraudActivityStore.cs` reads Accounts and Payments tables.
- Notifications contains `Notification.cs`, `NotificationService.cs`, `PaymentNotificationHandler.cs`, and `Adapters.cs`; `InMemoryNotificationRepository` is registered as a singleton. `AccountRecipientDirectory.cs` reads `accounts`.
- Reconciliation contains `ReconciliationModels.cs`, `ReconciliationService.cs`, and `InMemoryReconciliationRepository.cs`; `PayLink.Infrastructure.csproj` does not reference the Reconciliation project and the API controller returns HTTP 503.
- Audit contracts and type are in `src/PayLink.SharedKernel/Auditing/`; mapping is in `src/PayLink.Infrastructure/EntityConfigurations/AuditEventConfiguration.cs`; adapter is `src/PayLink.Infrastructure/Repositories/EfAuditLogger.cs`.
- Messaging state is configured by `src/PayLink.Infrastructure/DependencyInjection.cs`, mapped by `PayLinkDbContext.OnModelCreating`, and migrated by `20261216231040_AddMassTransitOutbox.cs` and `20261217152730_AlignMassTransitOutboxForV8.cs`.

### Logical data ownership diagram

```mermaid
flowchart TB
    subgraph Physical["One PostgreSQL database — paylink, default schema"]
        direction TB

        subgraph AccountsOwned["Accounts — logical owner"]
            A1[("accounts")]
            A2[("wallets")]
            A3[("ledger_entries")]
            A4[("holds")]
            A5[("topups")]
            A3 --> A2
            A4 --> A2
            A5 --> A2
        end

        subgraph PaymentsOwned["Payments — logical owner"]
            P1[("payments")]
            P2[("payment_idempotency")]
            P2 --> P1
        end

        subgraph CrossCutting["Cross-cutting and Infrastructure-owned"]
            X1[("audit_events")]
            X2[("InboxState / OutboxState / OutboxMessage")]
        end
    end

    subgraph Runtime["Runtime-owned, no relational table"]
        C1["Catalog: configuration singleton"]:::config
        F1["Fees: configuration and overlay"]:::config
        R1["Fraud: runtime state and limits"]:::memory
        N1["Notifications: in-memory repository"]:::memory
        L1["Reconciliation: in-memory repository"]:::memory
        B1["BillerIntegration: HTTP adapters"]:::memory
    end

    W["WalletService writes Accounts tables"]
    PS["Payment stores write Payments tables"]
    AL["EfAuditLogger stages audit_events"]
    OB["MassTransit stages integration messages"]

    FA["EfFraudActivityStore"] -.->|reads| A1
    FA -.->|reads| P1
    RD["AccountRecipientDirectory"] -.->|reads| A1
    WR["WalletRepository"] -.->|reads| A1
    WR -->|writes| A2
    WR -->|writes| A3
    WR -->|writes| A4
    WR -->|writes| A5

    W --> WR
    PS --> P1
    PS --> P2
    AL --> X1
    OB --> X2

    classDef config fill:#fff4cc,stroke:#a67c00,color:#000;
    classDef memory fill:#f3e6ff,stroke:#7b3f98,color:#000;
```

The solid arrows show write responsibility. Dotted arrows show existing cross-module reads. Yellow nodes are configuration-owned; purple nodes are in-memory only.

## Relevant Code Locations

- `src/PayLink.Infrastructure/Persistence/PayLinkDbContext.cs` — the single shared DbContext, inbox/outbox entity registration, and assembly-wide EF configuration discovery.
- `src/PayLink.Infrastructure/Persistence/MoneyConverter.cs` — global `Money` conversion.
- `src/PayLink.Infrastructure/DependencyInjection.cs` — DbContext lifetime, repository registrations, MassTransit outbox, consumers, and background services.
- `src/PayLink.Api/appsettings.json` — single connection string, catalog data, fee rules, biller configuration, and fraud limits.
- `src/PayLink.Infrastructure/Migrations/` — all schema and outbox migrations, including the empty hold-concurrency migration and cross-module backfill.
- `src/PayLink.Infrastructure/Migrations/PayLinkDbContextModelSnapshot.cs` — definitive current EF model and table inventory.
- `src/PayLink.Infrastructure/EntityConfigurations/` — EF mappings for all persisted business and audit entities.
- `src/PayLink.Accounts/WalletService.cs`, `IWalletOperations.cs`, and `IWalletRepository.cs` — Accounts write ownership and contracts.
- `src/PayLink.Accounts/BalanceCalculator.cs` — ledger-derived balances.
- `src/PayLink.Infrastructure/Repositories/WalletRepository.cs` — Accounts persistence adapter and cross-account reads.
- `src/PayLink.Payments/IPaymentStore.cs`, `IPaymentIdempotencyStore.cs`, and `IPaymentRecoveryStore.cs` — Payments persistence contracts.
- `src/PayLink.Infrastructure/Repositories/EfPaymentStore.cs` and `EfPaymentIdempotencyStore.cs` — Payments persistence adapters.
- `src/PayLink.Infrastructure/Repositories/EfFraudActivityStore.cs` — direct read-only access to Accounts and Payments tables.
- `src/PayLink.Infrastructure/Notifications/AccountRecipientDirectory.cs` — direct read-only access to Accounts.
- `src/PayLink.SharedKernel/Auditing/AuditEvent.cs`, `src/PayLink.Infrastructure/EntityConfigurations/AuditEventConfiguration.cs`, and `src/PayLink.Infrastructure/Repositories/EfAuditLogger.cs` — cross-cutting audit data path.
- `src/PayLink.Infrastructure/Fees/ConfiguredFeeConfigurationStore.cs` — in-memory fee overlay; no durable write.
- `src/PayLink.Fraud/PaymentLimitConfigurationStore.cs` and `src/PayLink.Fraud/FraudRuntimeState.cs` — in-memory fraud state.
- `src/PayLink.Notifications/Adapters.cs` — in-memory notification repository and simulated sender.
- `src/PayLink.Reconciliation/InMemoryReconciliationRepository.cs` — in-memory reconciliation state.
- `src/PayLink.Api/Controllers/Reconciliation/ReconciliationController.cs` — HTTP 503 fallback for missing production reconciliation persistence and port.
- `docs/design/er-diagram.puml` and `docs/design/README.md` — earlier design table inventory; not the current physical model.

## Related ADRs

- [ADR-001: Architecture and Design Style](./ADR-001-architecture-and-design-style.md) — establishes the Modular Monolith and Ports & Adapters structure in which these logical owners exist.
- [ADR-002: Module Communication](./ADR-002-module-communication.md) — explains the contracts and integration events used to access or announce changes to this data.
