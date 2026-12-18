# Strategy pattern: fee calculation

## Intent

Fee rules differ by biller and must be changeable without modifying the payment or fee-calculation flow. Each biller needs one selected fee algorithm.

## Where it lives

- Strategy contract: `src/PayLink.Fees/interfaces/IFeeStrategy.cs`
- Resolver contract: `src/PayLink.Fees/interfaces/IFeeStrategyResolver.cs`
- Calculator and strategies: `src/PayLink.Fees/`
- Configuration-backed resolver: `src/PayLink.Infrastructure/EntityConfigurations/ConfiguredFeeStrategyResolver.cs`

## How it works

`IFeeStrategy` defines `Calculate(Money amount)`. `FeeCalculator` asks `IFeeStrategyResolver` for the biller's strategy, then executes it. It also calculates the 40-percent default agent commission from the resulting fee.

The available strategies are:

| Strategy                | Rule                                                                                               |
| ----------------------- | -------------------------------------------------------------------------------------------------- |
| `FixedFeeStrategy`      | Returns a fixed fee                                                                                |
| `PercentageFeeStrategy` | Applies a percentage and a minimum fee                                                             |
| `TieredFeeStrategy`     | Returns the fee for the amount's configured tier                                                   |
| `PromotionFeeStrategy`  | Uses a zero fee during inclusive Cairo-calendar dates, otherwise delegates to the regular strategy |

`ConfiguredFeeStrategyResolver` builds the strategy dictionary from configured fee rules. Configuration changes rebuild the strategies for a biller while consumers continue to use `IFeeStrategy`.

## Why this pattern

- The payment flow depends on a fee interface rather than every rule implementation.
- Fee rules can be tested independently.
- A new fee algorithm can be introduced without changing `FeeCalculator`.
- Percentage and tier calculations use `decimal` and `Money`, avoiding binary floating-point currency arithmetic.

## Trade-offs

- Each fee type requires its own strategy class and configuration mapping.
- Promotion behavior adds a clock and Cairo time-zone dependency.
- Configuration is resolved at runtime, so invalid or unknown rules must be validated or rejected with a clear error.
- Strategy instances can retain configuration snapshots until the resolver rebuilds them.

## Tests

`FixedFeeStrategyTests`, `PercentageFeeStrategyTests`, `TieredFeeStrategyTests`, `PromotionFeeStrategyTests`, `FeeCalcTests`, and `ConfiguredFeeResolverTests`.
