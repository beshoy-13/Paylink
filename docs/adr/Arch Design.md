# ADR-0001: Architecture style: hexagonal modular monolith

- **Status:** Accepted
- **Date:** 2026-12-18 (decided in Phase 1, see `docs/design/README.md`)
- **Deciders:** PayLink team
- **Related:** ADR-0002 (module communication), ADR-0003 (data ownership), ADR-0004 (event-driven evolution)

## Context

PayLink holds customers' money in wallets, so correctness matters more than anything else: zero double charges and zero negative balances (NFR-1). Several flows must change wallet balances, payment state and the audit record together (hold, final charge, fee income, commission, refund), and FR-25 requires that a ledger entry and its audit record are never written apart.

The team has four people and about six weeks. The system has eight business modules (Accounts and Wallet, Biller Catalog, Payment Processing, Biller Integration, Fees and Commissions, Notifications, Fraud Checks, Reconciliation). New billers must be addable by touching only Biller Integration and configuration (NFR-4, hard case 8). The target load is 100 payments per second for one minute against mock billers (NFR-2).

## Options considered

### Option A: Layered monolith (one project, folders per layer)

Controllers, services and repositories in a single project.

- (+) Simplest to start and deploy.
- (-) Nothing stops any class from calling any other. Boundaries exist only by convention, so "adding a biller touches one module" would not be enforceable.
- (-) Four people editing the same project means constant merge conflicts.

### Option B: Hexagonal modular monolith (chosen)

One deployable application. One project per module. Each module owns its ports (interfaces) and domain rules. The API, persistence, notification providers and biller adapters are adapters around the core. Dependencies point inwards.

- (+) One process and one database transaction where needed (ledger entry and audit record together).
- (+) Boundaries are enforced by project references: the compiler rejects a call into another module's internals.
- (+) One Docker image and one compose service for the app.
- (+) Modules can be extracted later because they already talk through contracts.
- (-) A bug or a slow module can still affect the whole process. There is no per-module scaling.
- (-) The shared database needs discipline (see ADR-0003).

### Option C: Microservices (one service per module)

- (+) Independent scaling and deployment; strong fault isolation.
- (-) Hold, charge and audit would span services, so we would need sagas or two-phase commit for money movements. That is the highest-risk part of the system and the wrong place to add distributed failure modes.
- (-) Needs a broker, service discovery, several pipelines and several images for a four-person team and a fixed deadline.
- (-) Local deployment with `docker compose up` would start 8+ containers.

## Decision

We use **Option B**: a hexagonal modular monolith on .NET 10 with ASP.NET Core.

- One project per module under `src/` (`PayLink.Accounts`, `PayLink.Catalog`, `PayLink.Payments`, `PayLink.BillerIntegration`, `PayLink.Fees`, `PayLink.Notifications`, `PayLink.Fraud`, `PayLink.Reconciliation`), plus `PayLink.SharedKernel` (Money, event contracts), `PayLink.Infrastructure` (EF Core, DbContext) and `PayLink.Api` (host and controllers, wiring only).
- One test project per module under `tests/`, plus `PayLink.Api.IntegrationTests`.
- Modules own their interfaces (for example `IWalletOperations`, `IFeeCalculation`, `IBillerAdapter`, `INotificationDispatch`). Adapters implement them.

## Consequences

**Quality attributes**

| Attribute     | Effect of this choice                                                                                                                                                                                                                                                                                      |
| ------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Performance   | Calls between modules are in-process method calls with no network hop. The 100 payments/s target is realistic on one node if wallet writes are kept short. The wallet row (optimistic concurrency) is the likely bottleneck, so the load test must be run early.                                           |
| Availability  | One process means one failure domain. We mitigate by isolating each biller behind its adapter with a timeout (10 s), so one biller outage turns payments into `Unknown` without blocking other billers (NFR-3). Notifications and Reconciliation are the first candidates to leave the process (ADR-0004). |
| Modifiability | Adding a biller means one new `IBillerAdapter` implementation plus configuration (NFR-4). Project references make accidental coupling a compile error.                                                                                                                                                     |
| Correctness   | Ledger entry and audit record can share one database transaction (FR-25).                                                                                                                                                                                                                                  |

**Costs we accept**

- We cannot scale modules independently.
- Module discipline depends on reviewers watching project references in pull requests.
- `PayLink.Infrastructure` references many modules, so it is the one place where cross-module knowledge lives. It must stay wiring and persistence only.

## Revisit when

A module needs a different scaling profile or a different release cadence, or a single module's failure starts to affect payments in practice.
