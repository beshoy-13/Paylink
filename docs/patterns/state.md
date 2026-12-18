# State pattern: payment lifecycle

## Intent

A payment may follow only its nine allowed transitions. In particular, `Unknown` must never move directly to `Refunded`. Centralizing transition rules prevents services or orchestrators from introducing an invalid path.

## Where it lives

- `PaymentState` and its status-specific implementations: `src/PayLink.Payments/PaymentState.cs`
- Payment aggregate and state delegation: `src/PayLink.Payments/Payment.cs`
- Transition exception: `src/PayLink.Payments/InvalidPaymentTransitionException.cs`
- Lifecycle tests: `tests/PayLink.Payments.Tests/PaymentLifecycleTests.cs`

## How it works

`PaymentState` is abstract and defines `Status` and `TransitionTo(nextStatus)`. Each concrete state owns the transitions that are valid for that status:

| Current state                       | Allowed next states              |
| ----------------------------------- | -------------------------------- |
| `Initiated`                         | `FundsHeld`, `Rejected`          |
| `FundsHeld`                         | `SentToBiller`                   |
| `SentToBiller`                      | `Completed`, `Failed`, `Unknown` |
| `Unknown`                           | `Completed`, `Failed`            |
| `Failed`                            | `Refunded`                       |
| `Completed`, `Rejected`, `Refunded` | None                             |

`FinalPaymentState` is sealed against further transitions. It covers `Completed`, `Rejected`, and `Refunded`, and always throws `InvalidPaymentTransitionException`. `Payment` delegates `TransitionTo` to its current state, then updates lifecycle metadata for the new status.

## Why this pattern

- Every status keeps its own valid transitions in one place.
- Invalid transitions throw an exception and preserve the payment's existing status.
- State-specific rules are easier to test than a switch statement spread across services.
- `Unknown` cannot be refunded directly; it must first become `Failed`.

## Trade-offs

- The lifecycle is represented by eight concrete state classes instead of a compact transition table.
- Each state adds a small amount of class and maintenance overhead.
- The trade-off is stronger invariant protection and clearer ownership of transition rules.

## Tests

`PaymentLifecycleTests` covers all 64 possible status-to-status pairs: all nine allowed transitions and every invalid transition. It also verifies that rejected transitions preserve the original status and that a transition does not change the payment's financial details.
