# ADR-0002: How modules communicate

- **Status:** Accepted
- **Date:** 2026-12-18
- **Deciders:** PayLink team
- **Related:** ADR-0001, ADR-0003, ADR-0004

## Context

In a modular monolith the main risk is that modules slowly reach into each other. We need rules for two different kinds of interaction:

1. **Commands and queries that need an answer now.** Payments must place a hold in the wallet, ask Fees for the fee, ask Fraud for a verdict, and call a biller. The result decides what happens next, and several of these must succeed or fail together.
2. **Notifications that something happened.** When a payment completes, fails or becomes `Unknown`, Notifications must tell the customer. A failure there must never change the payment (hard case 5).

## Options considered

### Option A: Direct references to other modules' classes

- (+) Fastest to write.
- (-) Couples modules to internals; defeats ADR-0001 and NFR-4.

### Option B: Public interfaces (ports) for synchronous calls, plus in-process events for outcomes (chosen)

- Synchronous calls go through an interface owned by the module that provides the capability.
- Outcomes are published as events and consumed by subscribers.
- (+) Callers can be tested with fakes (the Payments tests already use a recording `IWalletOperations`).
- (+) The same events can later be moved to a broker without changing publishers (ADR-0004).
- (-) Two mechanisms to learn.
- (-) In-process events are lost if the process dies between saving the state and handling the event (addressed in ADR-0004).

### Option C: Everything through events or a message bus

- (+) Maximum decoupling.
- (-) Holding funds before calling the biller needs an immediate, consistent answer. Turning it into request/reply over a bus adds latency and failure modes to the most critical step.
- (-) Harder to reason about and to test within the deadline.

### Option D: REST calls between modules

- (-) A network hop and serialization inside one process, with no benefit until a module is actually extracted.

## Decision

We use **Option B**.

**Synchronous (ports):**

| Port                                                                    | Owned by                       | Used by                          |
| ----------------------------------------------------------------------- | ------------------------------ | -------------------------------- |
| `IWalletOperations`                                                     | Accounts                       | Payments, Fraud (block), Api     |
| `IFeeCalculation`                                                       | Fees                           | Payments                         |
| `IBillerAdapter`, `IBillerAdapterFactory`                               | BillerIntegration              | Payments                         |
| `INotificationDispatch`                                                 | Notifications                  | event handlers                   |
| `INotificationRepository`, `IRecipientDirectory`, `INotificationSender` | Notifications (outbound ports) | adapters in Infrastructure / Api |

**Events (Observer):** `PaymentProcessing`, `PaymentCompleted`, `PaymentRefunded` live in `PayLink.SharedKernel/Events`. Publishers raise them after their own state is saved. Subscribers implement `IEventHandler<TEvent>` (for example `PaymentNotificationHandler`).

**Rules**

1. A module may reference another module's _interfaces and contract types_, never its internal classes. `internal` is the default; types are `public` only when part of a contract.
2. Data a module needs from another module is obtained through a port, never by reading that module's tables (ADR-0003).
3. An event handler must never undo or fail the change that raised the event.
4. Operations that must be atomic (ledger entry plus audit record, hold plus ledger entry) happen inside one module call, not across two.
5. Every consuming handler must be idempotent, because events can be delivered more than once (for example a duplicate TopUpNet callback must not send a second SMS; Notifications enforces one message per payment, template and channel).

## Consequences

- Hard cases 5 and 6 are satisfied by design: the payment completes whether or not the SMS works, and duplicate outcomes are absorbed by idempotent handlers.
- Contracts become the review surface: changing a port or an event needs agreement from its consumers.
- Event delivery is best effort in-process. See ADR-0004 for durability.

## Revisit when

A module is extracted into its own service. At that point its ports become network APIs and its events move to the broker.
