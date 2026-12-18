# Chain of Responsibility pattern: fraud assessment

## Intent

Fraud checks must run in a fixed order and stop at the first rejection. Adding or changing a check should not require changes to the other rules.

## Where it lives

- Chain base and context: `src/PayLink.Fraud/Chain/`
- Chain construction: `src/PayLink.Fraud/FraudAssessment.cs`
- Rule implementations: `src/PayLink.Fraud/Chain/Rules/`
- Tests: `tests/PayLink.Fraud.Tests/FraudAssessmentTests.cs`

## How it works

`FraudRule.SetNext` links one rule to another. `FraudAssessment.BuildChain` creates this order:

1. `TemporaryBlockRule`
2. `AccountStatusRule`
3. `AmountLimitsRule`
4. `VelocityRule`
5. `DailyLimitRule`

`FraudAssessment` calls only the head of the chain. `HandleAsync` passes the context to `CheckAsync`. A rule returns `null` to pass control to the next rule or returns a deny decision to stop the chain. With no remaining rule, the request is allowed.

The velocity rule counts persisted and recent attempts, blocks on the sixth attempt within 60 seconds, and applies a 10-minute block. Old attempts are removed when the configured window expires. The daily limit is calculated using the Cairo calendar day.

## Why this pattern

- Rules have one responsibility and can be added or reordered without changing `FraudAssessment`.
- Cheap, short-circuit checks run before broader account and persistence checks.
- A denial reason comes from the rule that rejected the payment.
- Every rule follows the same pass-or-deny contract.

## Trade-offs

- Rule order is only explicit in `BuildChain`; it is not enforced by types or configuration.
- A rule that accidentally passes instead of denying can allow later rules to run and change the outcome.
- The chain is built for every `FraudAssessment` instance, although the rules are stateless apart from their dependencies.
- Long chains can be harder to inspect than a direct sequence, especially across many files.

## Tests

`FraudAssessmentTests` covers temporary and account blocks, amount limits, velocity boundaries, persisted activity, daily limits, and Cairo-day boundaries.
