# ElectroCo v2 change report

## Change request

ElectroCo released version 2 of its API. Only the biller integration may change. No other module, configuration value or consumer of the biller contract may change.

## What ElectroCo changed

| Area            | v1                                                                           | v2                                                           |
| --------------- | ---------------------------------------------------------------------------- | ------------------------------------------------------------ |
| Paths           | `/bills/{meter}`, `/payments`, `/payments/{ref}`                             | `/v2/bills/{customer}`, `/v2/payments`, `/v2/payments/{ref}` |
| Payment request | `paymentReference`, `meterNumber`, `amount`                                  | `reference`, `customerNumber`, `amount`                      |
| Bill reply      | `amount`                                                                     | `amountDue`                                                  |
| Payment reply   | `status`, `billerReference`, `reason`                                        | `result`, `transactionId`, `message`                         |
| Status words    | `succeeded`, `refused`, `accepted` or `processing` or `pending`, `not_found` | `SUCCESS`, `REJECTED`, `PENDING`, `NOT_FOUND`                |

## How the integration absorbs it

`ElectroCoAdapter` still implements `IBillerAdapter` and still returns the same `BillerPaymentStatus` values. It maps `SUCCESS` to Succeeded, `REJECTED` to Refused, `PENDING` to Accepted and `NOT_FOUND` to NotFound. Anything else, a timeout or an unreadable answer is Unknown, so a hold is never released by mistake. The catalog field `meterNumber` is unchanged. Only the wire name changed, inside the adapter.

## What did not change

Payments, Catalog, Fees, Fraud, Accounts, Notifications, Infrastructure, the API project, `appsettings.json` and `docker-compose.yml`. The base URL is the same.

## How it was verified

- Tests first: `ElectroCoAdapterTests` was rewritten to the v2 contract and failed, then the adapter was changed and the tests passed (see the commit order below).
- A full-solution rerun is not green in the current worktree; `PayLink.Payments.PaymentOrchestrator` contains a syntax error that prevents the Payments and dependent projects from compiling. This report's adapter-specific claim must be re-run after that build issue is fixed.
- The count of changed files outside the integration, the ElectroCo mock and its tests is shown below.

## Files changed

- mocks/ElectroCo/Program.cs
- src/PayLink.BillerIntegration/ElectroCoAdapter.cs
- src/PayLink.BillerIntegration/ElectroCoModels.cs
- tests/PayLink.BillerIntegration.Tests/ElectroCoAdapterTests.cs

Changed files outside BillerIntegration, the ElectroCo mock and their tests: 0

## Commit order

- `20e9273` test(billers): specify the ElectroCo v2 contract (failing)
- `da24279` feat(billers): adapt the ElectroCo integration to the v2 contract
- `2d50854` feat(mocks): serve the ElectroCo v2 contract
