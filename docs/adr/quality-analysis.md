# Quality analysis: performance, availability, modifiability

Applies to ADR-0001 to ADR-0004: a hexagonal modular monolith, one PostgreSQL database, ports plus events between modules, and a RabbitMQ broker for Notifications and Reconciliation.

**Evidence status:** the numbers below are targets from the brief and design estimates. They are not measured capacity claims. A value is evidence only when produced by a repeatable load test against the running Compose deployment.

## 1. Performance (target: 100 payments/s sustained for 60 s against the mock billers)

**Where time goes in one payment:** idempotency lookup, catalog check, fraud checks, fee calculation, hold (database write), biller call, then completion (database write). All module calls are in-process. The only slow steps are the two wallet writes and the biller call.

**Main bottleneck: the wallet.** Every payment writes ledger entries for one wallet. Optimistic concurrency keeps balances correct (no negative balance, hard case 4), but two payments on the same wallet at the same moment will conflict and one must retry or be rejected. Different customers do not conflict, so a load test spread over many wallets scales; a test using one wallet will not and is not the real workload.

**Second risk: the biller call.** ElectroCo is fast (under 1 s) but AquaCo takes 2 to 4 s and the timeout is 10 s. A held thread per slow call limits throughput if calls are synchronous. The call must be `async` all the way down, and the HTTP client needs a timeout of 10 s so a slow biller cannot hold resources.

**Design decisions that help**

- Balances are computed from the ledger. For a customer with a long history this gets slower, so the load test must use realistic ledger sizes. If it is too slow, the fix is a snapshot or a cached balance entry in the same transaction, never an overwritten balance (FR-5).
- Notifications no longer run inside the payment request after ADR-0004, so SMS latency does not count.

**How to measure:** k6 or NBomber, 100 requests/s for 60 s, many wallets, ElectroCo mock at normal latency. Record p50, p95, p99, error rate and database CPU.

**Measured result: not measured.** No k6/NBomber script or benchmark run is present in the repository, so this target must not be reported as a measured throughput result.

## 2. Availability

**Failure isolation (NFR-3):** each biller sits behind its own adapter with a 10 s timeout. If ElectroCo is down, its payments become `Unknown` with the hold kept, and AquaCo and TopUpNet payments keep completing. Test: stop the ElectroCo mock, then pay an AquaCo bill.

**Money safety under failure**

- Hold before the biller call, so a crash never charges without reserving.
- `Unknown` is never refunded automatically. It is re-queried at 1, 5 and 15 minutes, then waits for reconciliation. This favours "never refund wrongly" over "resolve fast".
- Idempotency keys make client retries safe (hard case 1).

**Single points of failure**
| Component | Impact if it fails | Mitigation |
|---|---|---|
| API process | No payments | Restart policy in compose; stateless, so more instances are possible |
| PostgreSQL | No payments | Accepted for this project. Production would add a replica and backups |
| RabbitMQ | Notifications and reconciliation events wait; **payments continue** | Queues are durable; consumers catch up on restart |

**Known gap:** the monolith is one failure domain, so a bug in one module can take down all of them. We accept this (ADR-0001) and keep the risk low with module tests and isolated adapters.

## 3. Modifiability

**New biller (NFR-4, hard case 8).** Add one `IBillerAdapter` implementation, register it with the factory by biller code, and add configuration and a catalog row. No change to Payments, Wallet, Fees or Notifications. Test: count changed files outside BillerIntegration and configuration in `git diff` (target 0).

**ElectroCo v2 (changed field names, piasters instead of pounds, signed requests).** All three changes stay inside the ElectroCo adapter: map the new fields, convert piasters to `Money` at the boundary (divide by 100), and sign outgoing requests. The rest of the system only sees `BillInquiryResult` and `BillerPaymentResult`. The report must list the exact files changed.

**New fee rule or notification channel.** A new `IFeeStrategy` or `INotificationSender`, plus configuration. Existing strategies and senders are untouched.

**What protects this:** project references make an illegal dependency a compile error, and the pull request template asks reviewers to check it.

## Trade-offs accepted

| We chose                                     | We gave up                                         |
| -------------------------------------------- | -------------------------------------------------- |
| One database and process                     | Independent scaling and fault isolation of modules |
| Correctness over speed on `Unknown` payments | Faster resolution of stuck payments                |
| A broker for two modules only                | Simplicity of a single runtime                     |
