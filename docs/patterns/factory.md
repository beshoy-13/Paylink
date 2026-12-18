# Factory pattern: choosing the adapter by biller code

## Intent

Payments knows only a biller code from the catalog. A factory returns the right adapter for that code.

## Where it lives

- `IBillerAdapterFactory.Create(billerCode)`
- `BillerAdapterFactory` in `src/PayLink.BillerIntegration/BillerAdapterFactory.cs`
- Registration in `BillerIntegrationModule.cs`

## How it works

The factory receives every registered `IBillerAdapter` from dependency injection and builds a case-insensitive dictionary keyed by `BillerCode`. `Create` returns the match. Two adapters with the same code, or an unknown code, throw `InvalidOperationException`, so a configuration mistake fails loudly instead of paying the wrong biller.

## Why this pattern

- Adding a biller means one new adapter, one registration line and configuration. The factory and Payments do not change.
- The factory is the only place that knows which adapters exist.

## Trade-offs

- The lookup happens at runtime, so a missing registration shows up when the code is used, not at compile time. Tests and startup checks cover this.

## Tests

`BillerAdapterFactoryTests`, `BillerIntegrationModuleTests`, `NewBillerIntegrationTests`.
