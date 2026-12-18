# Adapter pattern: biller integration

## Intent

Billers speak different protocols and use different status words. The Payments module should not know any of that. An adapter converts each biller's protocol into one contract, `IBillerAdapter`.

## Where it lives

- Contract: `src/PayLink.BillerIntegration/IBillerAdapter.cs` (`InquireAsync`, `PayAsync`, `GetStatusAsync`)
- ElectroCo: `ElectroCoAdapter.cs`, REST and JSON
- AquaCo: `AquaCoAdapter.cs`, SOAP-style XML
- TopUpNet: `TopUpNetAdapter.cs`, REST plus an asynchronous callback handled by `BillerCallbacks.cs`

## How it works

Each adapter sends the biller's own request format and maps the reply to `BillerPaymentStatus`: Succeeded, Refused, Accepted, Unknown or NotFound. A timeout, a server error or an unreadable answer always maps to Unknown, never to Refused. That keeps the hold in place until the real outcome is known, so a slow biller can never cause a wrong refund.

| Situation                   | ElectroCo | AquaCo    | TopUpNet                  |
| --------------------------- | --------- | --------- | ------------------------- |
| Biller accepts and finishes | Succeeded | Succeeded | Accepted, then a callback |
| Biller refuses              | Refused   | Refused   | Refused                   |
| Timeout or server error     | Unknown   | Unknown   | Unknown                   |

## Why this pattern

- Payments depends only on the interface, so billers can change or be added without touching it (hard case 8, `NewBillerIntegrationTests`).
- Each protocol detail stays in one class and is tested with a fake HTTP handler, with no network.

## Trade-offs

- One class per biller, and some mapping code repeats between adapters.
- Mapping rules have to be decided per biller, for example what "not found" means during a re-query.

## Tests

`ElectroCoAdapterTests`, `AquaCoAdapterTests`, `TopUpNetAdapterTests`, `BillerCallbackServiceTests`.

## TDD evidence (TopUpNet adapter)

- `9fd22dd` test(billers): add failing TopUpNet adapter tests
- `32007a9` feat(billers): implement TopUpNet adapter
