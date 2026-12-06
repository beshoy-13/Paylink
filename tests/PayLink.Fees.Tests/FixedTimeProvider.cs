// namespace PayLink.Fees.Tests;

// // A frozen clock. TimeProvider is the built-in .NET abstraction for "what time is it",
// // so production code never calls DateTime.Now and tests control time completely.
// internal sealed class FixedTimeProvider : TimeProvider
// {
//     private readonly DateTimeOffset _utcNow;

//     public FixedTimeProvider(DateTimeOffset utcNow)
//     {
//         _utcNow = utcNow;
//     }

//     public override DateTimeOffset GetUtcNow()
//     {
//         return _utcNow;
//     }
// }