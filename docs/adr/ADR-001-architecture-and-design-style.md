# ADR-001: Architecture and Design Style

## Status

Accepted.

The structural decision is adopted in the current solution: PayLink is one deployable ASP.NET Core application divided into business modules, with domain/application code separated from technology adapters. Some individual capabilities are not yet wired into the production host, and a few boundaries are compromised in practice; those limitations are recorded below rather than treated as a different architecture.

## Date

2026-12-18

## Context

PayLink is a bill-payment and wallet backend. Its business capabilities include Accounts and Wallet, Payments, Biller Catalog, Biller Integration, Fees and Commissions, Fraud Assessment, Notifications, and Reconciliation. The system must protect customer funds, maintain a reliable payment lifecycle, tolerate biller timeouts, deduplicate requests, record ledger movements, and remain practical for a student project team to build, test, and operate.

The repository contains one API host, `src/PayLink.Api`, and separate C# projects for the business modules. It also contains `PayLink.SharedKernel` for genuinely cross-cutting concepts and `PayLink.Infrastructure` for EF Core, PostgreSQL, MassTransit/RabbitMQ, configuration-backed adapters, and in-memory development adapters. The solution is described as a modular monolith in `README.md` and `docs/design/README.md`.

Two separate architectural questions must be answered:

1. **Deployment granularity:** should each business capability be an independently deployed service, or should the capabilities be modules inside one application?
2. **Dependency style:** should business rules depend directly on frameworks and external systems, or should the core define contracts that adapters implement?

The team's answer is **Modular Monolith** for deployment granularity and **Hexagonal Architecture (Ports & Adapters)** for dependency style. This ADR deliberately does **not** describe the final architecture as Clean Architecture. Clean Architecture was considered, and some older planning material used that wording, but the current design documentation and source organization use the Hexagonal terminology and dependency model.

## Problem Being Addressed

PayLink has several business capabilities with different responsibilities but a shared operational context. A poor structural choice would create one of two failure modes:

- If everything is placed in a single undifferentiated codebase, payment, wallet, fee, fraud, and notification rules become difficult to isolate. A change to one capability would spread changes across unrelated code, and the business rules would be hard to test without a database or message broker.
- If every capability is deployed independently from the start, the team must immediately solve service discovery, network failures, distributed transactions, independent data stores, deployment pipelines, and asynchronous consistency. Those costs are not justified by the current scale of the project.

The problem is therefore to obtain clear business boundaries and replaceable technology dependencies without prematurely accepting distributed-system complexity.

## Options Considered

### Option 1: Layered Monolith

A traditional layered monolith separates presentation, application, domain, and persistence layers. It is simple to start and familiar to implement in ASP.NET Core.

Its weakness is that layers do not necessarily align with business capabilities. Without explicit module boundaries, the application layer can freely call any service and the persistence layer can expose shared tables to every caller. Business logic from Payments, Wallet, and Fees can become coupled through convenience methods or shared entities. For PayLink, where financial correctness depends on clear ownership of payment state and wallet ledger state, this would make accidental coupling likely.

### Option 2: Modular Monolith

A modular monolith keeps one deployable application but organizes code into explicit business modules. Each module owns its use cases, business rules, contracts, and data responsibilities. Modules interact through public contracts or integration events rather than through each other's internal classes.

This option matches PayLink's scale. The modules are logically separated, but they share one build, one process, one deployment unit, and currently one PostgreSQL database. This keeps builds, debugging, local execution, and testing manageable. It also leaves open a future extraction path: a module with sufficiently clear contracts could become a separate service later if operational requirements justify it.

The trade-off is that module boundaries are conventions enforced by project structure and discipline, not by network isolation. A developer can still add a project reference or use the shared DbContext in a way that bypasses the intended boundary.

### Option 3: Microservices

Microservices offer independent deployment, independent scaling, and stronger runtime isolation between capabilities. They also require network communication, service discovery, distributed failure handling, separate data ownership, eventual consistency, and sophisticated operational tooling.

These costs are disproportionate for PayLink at this stage. The requirements concern correctness of a shared financial workflow more than independent scaling of individual capabilities. Splitting Payments, Wallet, Catalog, Fees, Fraud, and Notifications into separate services would make the central pay-bill workflow a distributed transaction problem before the core rules are stable. Microservices remain a possible future evolution, not the current decision.

### Option 4: Clean Architecture

Clean Architecture also emphasizes inward dependencies and separation of concerns. Its concentric-ring terminology and typical project organization are useful, but it is not the label adopted for PayLink.

PayLink's implementation is better described as Hexagonal Architecture because the team models **ports** explicitly as module-owned interfaces and **adapters** as concrete implementations of those ports. The reasoning is about keeping business logic independent of EF Core, PostgreSQL, RabbitMQ, and HTTP clients, not about conforming to a prescribed set of concentric project layers. Calling the result Clean Architecture would obscure the actual design language used in the repository and in the team's design documentation.

### Option 5: Hexagonal Architecture (Ports & Adapters)

Hexagonal Architecture places business logic at the centre. External technologies connect to the application through adapters:

- **Domain:** business concepts and rules, such as `Payment`, `PaymentState`, `Wallet`, `LedgerEntry`, `Hold`, and `Money`.
- **Application:** use-case coordination, such as `PaymentOrchestrator`, `PaymentRecoveryService`, `WalletService`, `FeeCalculator`, and `PaymentNotificationHandler`.
- **Ports:** interfaces that express what the application needs or exposes, such as `IWalletOperations`, `IPaymentStore`, `IFeeCalculation`, `IBillerAdapter`, and `IEventPublisher`.
- **Adapters:** concrete implementations that connect ports to technologies, such as `EfPaymentStore`, `WalletRepository`, `MassTransitEventPublisher`, `ElectroCoAdapter`, `AquaCoAdapter`, and the configuration-backed catalog and fee adapters.
- **Infrastructure:** the technology-bearing layer containing EF Core mappings, migrations, MassTransit configuration, HTTP clients, and in-memory development adapters.

This style is well suited to PayLink because the business rules are the valuable part of the system. The database, broker, and biller protocols are replaceable mechanisms. Tests can exercise `PaymentOrchestrator` with interface-based doubles while integration tests verify the real PostgreSQL and MassTransit adapters separately.

## Decision

PayLink shall be implemented as a **Modular Monolith with Hexagonal Architecture (Ports & Adapters)**.

1. **One deployable application:** `PayLink.Api` is the composition root and HTTP entry point. The business modules are separate projects but run inside the same application process.
2. **Explicit module boundaries:** Accounts, Payments, Catalog, BillerIntegration, Fees, Fraud, Notifications, and Reconciliation each have their own project, contracts, and responsibilities. `SharedKernel` is reserved for genuinely shared concepts; it is not a container for all entities used by more than one module.
3. **Ports inside the core:** module/application code depends on interfaces rather than on EF Core, Npgsql, MassTransit, or concrete HTTP clients.
4. **Adapters outside the core:** `PayLink.Infrastructure` implements persistence, messaging, configuration, and recipient-lookup ports. BillerIntegration contains its own outbound HTTP adapters behind its adapter contracts.
5. **No Clean Architecture claim:** the design is Hexagonal. Clean Architecture remains an alternative that was considered and rejected as the descriptive model for this codebase.

## Detailed Rationale

### Why the Modular Monolith fits PayLink

The business capabilities are tightly connected in one user journey. A pay request needs fee calculation, catalog validation, fraud assessment, wallet reservation, biller communication, payment state transitions, and notification. These steps must be coordinated carefully, and most of them must agree about one payment identifier. Keeping them in one process allows the team to reason about the workflow as a sequence of in-process operations while still separating who owns each rule.

The monolith also reduces operational risk. A single API can be built, containerized, and run with Docker Compose alongside PostgreSQL, RabbitMQ, and the mock billers. Developers can reproduce failures locally without coordinating multiple service deployments. For an academic project with a fixed delivery period, that reduction in operational work allows more attention to financial correctness and tests.

The module boundaries provide the maintainability benefit usually sought through microservices. Each module has a project that can be tested independently, and cross-module dependencies pass through contracts. If Notifications or Reconciliation later needs independent scaling, its contracts and handlers provide a plausible extraction seam. No such extraction is implemented today.

### Why Hexagonal Architecture fits PayLink

The most important PayLink rules should be testable without infrastructure. `PaymentState` enforces valid lifecycle transitions; `PaymentIdempotencyService` handles repeated keys and fingerprint conflicts; `BalanceCalculator` derives wallet balances from ledger entries; `FeeCalculator` selects fee strategies; and `FraudAssessment` evaluates account and payment activity. None of these rules should require RabbitMQ or an HTTP biller call to be unit tested.

Ports make that possible. `IPaymentStore` tells the Payments application that a payment can be saved without exposing `PayLinkDbContext`. `IPaymentIdempotencyStore` expresses an atomic claim on `(AccountId, Key)` without exposing PostgreSQL. `IWalletOperations` lets Payments reserve, release, and complete funds while Accounts continues to own ledger entries and holds. `IBillerAdapterFactory` hides which external biller protocol is selected. `IEventPublisher` hides MassTransit behind a small application-facing interface.

The adapter side can then change independently. Fee rules and the catalog currently come from configuration rather than database tables; notification senders are in-memory simulations; biller adapters use typed `HttpClient`s. None of these choices changes the payment workflow's contracts. A future EF notification repository or a new biller adapter can replace the current adapter without rewriting the orchestrator.

### Port ownership is practical, not dogmatic

The repository uses two valid port-ownership styles:

- **Provider-owned contracts:** `IWalletOperations` is owned by Accounts and implemented by `WalletService`; `IFeeCalculation` is owned by Fees and implemented by `FeeCalculator`; `IBillerAdapter` and `IBillerAdapterFactory` are owned by BillerIntegration and implemented by adapters in the same module. These contracts describe a capability a module offers.
- **Consumer-owned contracts:** `IBillerCatalog`, `IFraudAssessment`, and `IWalletLocator` are declared in Payments because the payment workflow defines what it needs from other capabilities. Catalog and Fraud depend on Payments to implement those contracts.

Consumer-owned ports are a recognised Hexagonal technique, but they create project references in both directions between modules. This is a compromise compared with a stricter interpretation in which every module only owns its inbound API. It is still preferable to letting Payments reach into Catalog's or Fraud's internal classes. The ADR records this as a deliberate seam with a cost, not as perfect isolation.

### Relationship to earlier design material

The older `docs/design/architecture-diagram.puml` states that payment events are in-process and that no RabbitMQ broker is introduced. That statement no longer matches the implementation: `MassTransitEventPublisher`, three MassTransit consumers, RabbitMQ configuration, and EF Core outbox tables are present. `docs/design/README.md` does describe the architecture as Hexagonal within a modular monolith, while one entry in `docs/prompt-log.md` records an earlier prompt using Clean Architecture wording. This ADR follows the current source code and the confirmed Hexagonal terminology. See [ADR-002](./ADR-002-module-communication.md) for the current messaging decision.

## Consequences and Trade-offs

### Positive consequences

- **Clearer module responsibilities.** Each capability has a project boundary and a set of contracts that define how other code may use it.
- **Business logic is less coupled to technology.** Domain and application projects do not reference EF Core, Npgsql, or MassTransit.
- **Replaceable external dependencies.** Persistence, messaging, biller protocols, fee configuration, and notification delivery sit behind adapters.
- **Better unit testing.** Orchestration and domain rules can be tested with interface-based doubles, while infrastructure adapters have their own integration tests.
- **Lower operational complexity.** One application is simpler to build, deploy, debug, and run locally than a set of cooperating services.
- **Evolution path.** Contracts provide seams for future extraction without forcing a distributed design now.

### Trade-offs and current compromises

- **More abstractions.** Ports and adapters add interfaces, DTOs, mapping code, and DI registrations.
- **DI composition is significant.** `AddInfrastructure`, `AddAccountsModule`, `AddFeesModule`, `AddBillerCatalog`, and `AddBillerIntegration` must be coordinated correctly in `Program.cs`.
- **Boundaries require discipline.** Nothing in a modular monolith prevents a developer from adding a direct project reference, using the shared DbContext, or modifying another module's entity.
- **No independent deployment.** All modules share one deployment unit. A change to any module requires redeploying the application.
- **Mixed port ownership.** Consumer-owned and provider-owned contracts coexist, producing cross-module project references such as Catalog → Payments and Fraud → Payments while Payments also references Accounts, BillerIntegration, and Fees.
- **Infrastructure visibility into domain internals.** `PayLink.Payments` grants `InternalsVisibleTo` to `PayLink.Infrastructure` so EF Core can persist the private state object behind `Payment.Status`. This is a practical persistence compromise.
- **Incomplete production wiring.** `AddPaymentsModule` is commented out in `Program.cs`, `IWalletLocator` has only test implementations, and Reconciliation endpoints return HTTP 503. The architectural style is adopted; some module integrations are still unfinished.
- **Shared physical infrastructure.** One PostgreSQL database, one `PayLinkDbContext`, and EF model discovery across the Infrastructure assembly do not provide physical isolation. Logical ownership is described in [ADR-003](./ADR-003-data-ownership.md).

## Implementation in PayLink

### Project structure and dependency direction

`PayLink.slnx` defines three folders: `/src/`, `/tests/`, and `/mocks/`. The `src` folder contains 11 projects:

- `PayLink.Api` — HTTP host and composition root.
- `PayLink.SharedKernel` — `Money`, `AuditEvent`, `IAuditLogger`, event contracts, and `IEventPublisher`; it has no project references.
- Eight business modules: `PayLink.Accounts`, `PayLink.Payments`, `PayLink.Catalog`, `PayLink.BillerIntegration`, `PayLink.Fees`, `PayLink.Fraud`, `PayLink.Notifications`, and `PayLink.Reconciliation`.
- `PayLink.Infrastructure` — EF Core, PostgreSQL, MassTransit/RabbitMQ, configuration adapters, migrations, and repository implementations.

Verified dependency direction:

| Project | Verified project references | Interpretation |
|---|---|---|
| `PayLink.SharedKernel` | None | Innermost shared concepts. |
| `PayLink.Accounts` | SharedKernel | Domain and wallet application logic. |
| `PayLink.BillerIntegration` | SharedKernel | Biller contracts and HTTP adapters. |
| `PayLink.Fees` | SharedKernel | Fee domain and calculation logic. |
| `PayLink.Notifications` | SharedKernel | Notification domain and handler. |
| `PayLink.Reconciliation` | SharedKernel | Reconciliation domain and service. |
| `PayLink.Payments` | Accounts, BillerIntegration, Fees, SharedKernel | Orchestration depends on public ports and provider modules. |
| `PayLink.Catalog` | Payments, SharedKernel | Implements Payments-owned `IBillerCatalog`. |
| `PayLink.Fraud` | Accounts, Payments, SharedKernel | Implements Payments-owned `IFraudAssessment`; uses account/payment domain types. |
| `PayLink.Infrastructure` | SharedKernel and eight business modules; not Reconciliation | Outermost adapter layer in this solution. |
| `PayLink.Api` | SharedKernel, all eight business modules, Infrastructure | Composition root and inbound HTTP adapter. |

No domain/application module references `PayLink.Infrastructure`. No EF Core, Npgsql, or MassTransit package is referenced by a domain module. `PayLink.Infrastructure.csproj` contains the EF Core, Npgsql, and MassTransit packages.

### Dependency injection and module registration

`src/PayLink.Api/Program.cs` is intentionally thin. It registers controllers, OpenAPI, problem details, exception handling, authentication/authorization, and then calls module registration extensions. `AddInfrastructure`, `AddFeesModule`, `AddBillerCatalog`, `AddAccountsModule`, and `AddBillerIntegration` are active. `AddPaymentsModule` is present only as a commented line, so the orchestrator is composed in integration tests rather than in the shipped API host.

The registration extensions are:

- `DependencyInjection.AddInfrastructure` in `src/PayLink.Infrastructure/DependencyInjection.cs`.
- `AccountsModule.AddAccountsModule` in `src/PayLink.Accounts/AccountsModule.cs`.
- `FeesModule.AddFeesModule` in `src/PayLink.Fees/FeesModule.cs`.
- `BillerIntegrationModule.AddBillerIntegration` in `src/PayLink.BillerIntegration/BillerIntegrationModule.cs`.
- `CatalogRegistration.AddBillerCatalog` in `src/PayLink.Infrastructure/Billers/CatalogRegistration.cs`.

### Verified ports and adapters

| Port | Owner | Adapter / implementation | Location of implementation |
|---|---|---|---|
| `IWalletOperations` | Accounts | `WalletService` | `src/PayLink.Accounts/WalletService.cs` |
| `IWalletRepository` | Accounts, internal | `WalletRepository` | `src/PayLink.Infrastructure/Repositories/WalletRepository.cs` |
| `IFeeCalculation` | Fees | `FeeCalculator` | `src/PayLink.Fees/FeeCalculator.cs` |
| `IBillerAdapter`, `IBillerAdapterFactory` | BillerIntegration | `ElectroCoAdapter`, `AquaCoAdapter`, `BillerAdapterFactory` | `src/PayLink.BillerIntegration/` |
| `IBillerCatalog` | Payments, consumer-owned | `BillerCatalogAdapter` | `src/PayLink.Catalog/BillerCatalogAdapter.cs` |
| `IFraudAssessment` | Payments, consumer-owned | `FraudAssessment` | `src/PayLink.Fraud/FraudAssessment.cs` |
| `IPaymentStore`, `IPaymentRecoveryStore` | Payments | `EfPaymentStore` | `src/PayLink.Infrastructure/Repositories/EfPaymentStore.cs` |
| `IPaymentIdempotencyStore` | Payments | `EfPaymentIdempotencyStore` | `src/PayLink.Infrastructure/Repositories/EfPaymentIdempotencyStore.cs` |
| `IEventPublisher` | SharedKernel | `MassTransitEventPublisher` | `src/PayLink.Infrastructure/Events/MassTransitEventPublisher.cs` |
| `IEventHandler<TEvent>` | SharedKernel | `PaymentNotificationHandler` | `src/PayLink.Notifications/PaymentNotificationHandler.cs` |
| `IRecipientDirectory` | Notifications | `AccountRecipientDirectory` | `src/PayLink.Infrastructure/Notifications/AccountRecipientDirectory.cs` |

`IWalletLocator` is a genuine Payments-owned port, but it currently has no production implementation; only test fakes exist. `IPaymentQuery` does not exist anywhere in the repository and must not be cited as a PayLink contract.

### Architecture diagram

```mermaid
flowchart TB
    Client["HTTP client"]

    subgraph API["PayLink.Api — composition root"]
        Endpoints["Controllers, /health, OpenAPI"]
        Wiring["Program.cs and module DI extensions"]
    end

    subgraph Core["Business core — module boundaries in one process"]
        subgraph Application["Application / use-case coordination"]
            PayApp["Payments: PaymentOrchestrator, PaymentRecoveryService"]
            WalletApp["Accounts: WalletService"]
            FeeApp["Fees: FeeCalculator"]
            FraudApp["Fraud: FraudAssessment"]
            NotifyApp["Notifications: PaymentNotificationHandler"]
            ReconApp["Reconciliation: ReconciliationService"]
        end

        subgraph Domain["Domain / business rules"]
            PayDomain["Payments: Payment, PaymentState, PaymentIdempotency"]
            AccDomain["Accounts: Account, Wallet, LedgerEntry, Hold, TopUp"]
            CatDomain["Catalog: Biller, BillerService, RequiredField"]
            BillDomain["Biller Integration: adapter contracts"]
            FeeDomain["Fees: fee strategies"]
            FraudDomain["Fraud: rules and runtime state"]
            NotifyDomain["Notifications: Notification"]
            ReconDomain["Reconciliation: settlement and report models"]
        end

        PayApp --> PayDomain
        WalletApp --> AccDomain
        FeeApp --> FeeDomain
        FraudApp --> FraudDomain
        NotifyApp --> NotifyDomain
        ReconApp --> ReconDomain
    end

    subgraph Ports["Ports"]
        PWallet["IWalletOperations, IWalletLocator"]
        PCatalog["IBillerCatalog"]
        PFraud["IFraudAssessment"]
        PFee["IFeeCalculation"]
        PBiller["IBillerAdapter, IBillerAdapterFactory"]
        PPayment["IPaymentStore, IPaymentIdempotencyStore, IPaymentRecoveryStore"]
        PEvent["IEventPublisher, IEventHandler"]
    end

    subgraph Adapters["Adapters — PayLink.Infrastructure"]
        EF["EF Core repositories and entity configurations"]
        Bus["MassTransitEventPublisher and payment consumers"]
        Biller["ElectroCoAdapter, AquaCoAdapter"]
        Config["Catalog and fee configuration adapters"]
        NotifyAdapters["In-memory notification adapters"]
    end

    PG[("PostgreSQL — shared database")]
    MQ[("RabbitMQ")]
    External["External biller systems — mock APIs"]

    Client --> Endpoints
    Wiring --> Core
    Core --> Ports
    PWallet --> WalletApp
    PCatalog --> CatDomain
    PFraud --> FraudApp
    PFee --> FeeApp
    PBiller --> Biller
    PPayment --> EF
    PEvent --> Bus
    EF --> PG
    Bus --> MQ
    Biller --> External
    Config --> Core
    NotifyAdapters --> NotifyApp
```

The diagram shows logical boundaries and actual components. It does not show separate deployment units or separate databases.

## Relevant Code Locations

- `PayLink.slnx` — solution folders and project list.
- `src/PayLink.Api/Program.cs` — composition root and module registration call sites.
- `src/PayLink.Api/PayLink.Api.csproj` — API references to every module and Infrastructure.
- `src/PayLink.SharedKernel/` — `Money.cs`, `Auditing/`, and `Events/`.
- `src/PayLink.Infrastructure/PayLink.Infrastructure.csproj` — EF Core, Npgsql, and MassTransit packages.
- `src/PayLink.Infrastructure/DependencyInjection.cs` — scoped DbContext, repositories, publisher, bus, outbox, consumers, and background services.
- `src/PayLink.Payments/PayLink.Payments.csproj` — verified cross-project references and `InternalsVisibleTo`.
- `src/PayLink.Payments/PaymentOrchestrator.cs` — port-only orchestration.
- `src/PayLink.Accounts/IWalletOperations.cs` and `src/PayLink.Accounts/WalletService.cs` — provider-owned wallet port and implementation.
- `src/PayLink.Fees/interfaces/IFeeCalculation.cs` and `src/PayLink.Fees/FeeCalculator.cs` — provider-owned fee port and implementation.
- `src/PayLink.BillerIntegration/IBillerAdapter.cs`, `IBillerAdapterFactory.cs`, `ElectroCoAdapter.cs`, and `AquaCoAdapter.cs` — outbound adapter seam.
- `src/PayLink.Infrastructure/Events/MassTransitEventPublisher.cs` — `IEventPublisher` adapter.
- `docs/design/README.md` and `docs/design/architecture-diagram.puml` — earlier design context, including the now-outdated no-broker note.

## Related ADRs

- [ADR-002: Module Communication](./ADR-002-module-communication.md) — explains how module contracts, integration events, and the transactional outbox implement the communication side of this architecture.
- [ADR-003: Data Ownership and Persistence Boundaries](./ADR-003-data-ownership.md) — explains who owns the business data accessed through those ports and events.
