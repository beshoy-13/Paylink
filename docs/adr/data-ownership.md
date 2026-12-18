# ADR-0003: Who owns which data

- **Status:** Accepted
- **Date:** 2026-12-18
- **Deciders:** PayLink team
- **Related:** ADR-0001, ADR-0002

## Context

Money correctness depends on clear ownership of data. We need to decide (a) whether modules share one database or have their own, and (b) which module is the only writer of each table. Requirements that drive this:

- Balances are never stored; they are computed from ledger entries (FR-5).
- Every money movement has an audit record, written with it in one transaction (FR-25).
- A payment must be unique per idempotency key (FR-10).
- Schema migrations must be stored in the repository, with 10+ tables.

## Options considered

### Option A: One shared database, any module may read or write any table

- (+) Simplest queries and joins.
- (-) Hidden coupling. A change to the ledger schema could silently break Reconciliation or Payments, and nothing would show it.

### Option B: One PostgreSQL database, one owning module per table, access only through the owner's interface (chosen)

- (+) One transaction can still cover ledger entry and audit record.
- (+) One migration history, one container in compose.
- (+) Ownership is explicit, so extraction is possible later.
- (-) Isolation is by convention and review, not by the database. A shared `DbContext` could make cross-module queries too easy.

### Option C: Separate database (or schema) per module

- (+) Strongest isolation.
- (-) Atomic ledger and audit writes across modules become distributed transactions.
- (-) More containers, connection strings and migration sets than the team can run and test in the time available.

## Decision

**Option B.** One PostgreSQL 17 database. Each table has exactly one owning module, and only that module writes it.

| Module             | Owns                                                                         |
| ------------------ | ---------------------------------------------------------------------------- |
| Accounts & Wallet  | Account, Wallet, LedgerEntry, Hold, TopUp                                    |
| Biller Catalog     | Biller, BillerService, RequiredField                                         |
| Payment Processing | Payment, PaymentStatusHistory, RefundRequest, PaymentIdempotency, AuditEvent |
| Biller Integration | BillerIntegration, BillerCallback                                            |
| Fees & Commissions | FeeRule, Promotion, Commission                                               |
| Fraud Checks       | FraudRule, FraudAssessment, ConfigSetting                                    |
| Notifications      | Notification                                                                 |
| Reconciliation     | SettlementFile, ReconciliationRun, ReconciliationItem                        |

**Supporting rules**

1. **Persistence layout:** repository interfaces are owned by their module; implementations, `PayLinkDbContext` and migrations live in `PayLink.Infrastructure`; entity configurations belong to the owning module.
2. **No balance columns.** Wallet balances are computed from `LedgerEntry` (`BalanceCalculator`). Money columns are `NUMERIC(18,2)`.
3. **Audit is cross-cutting but owned by Payments.** `AuditEvent` stays in Payment Processing so that we do not create a ninth module. Other modules write audit records through an `IAuditWriter`-style port, in the same transaction as their change.
4. **Uniqueness is enforced by the database:** `(AccountId, Key)` on `PaymentIdempotency`, `PaymentId` on `Hold` and `Commission`, `(BillerIntegrationId, ExternalEventId)` on `BillerCallback`, and `FileHash` on `SettlementFile`.
5. **Reads across modules** go through the owner's port. Reconciliation reads payments through a Payments port, not the `Payment` table.

## Consequences

- Reviewers check that no module queries a table it does not own.
- Reconciliation depends on a Payments port; that port must exist before reconciliation can run end to end.
- Extracting a module later means giving it its own schema and moving its tables, with no logic change.

## Honest implementation status (update before submission)

- Ownership is documented in the design pack and the ER diagram.
- The idempotency store is currently a port with an in-memory fake in tests; the database-backed adapter and its unique constraint are not yet implemented, so the cross-process guarantee for hard case 1 is **not yet proven**.
- Notification records currently use an in-memory repository.

## Revisit when

A module needs its own scaling or retention rules, or the shared `DbContext` starts being used for cross-module queries.
