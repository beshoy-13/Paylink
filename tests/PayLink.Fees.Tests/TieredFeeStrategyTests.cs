// namespace PayLink.Fees.Tests;

// [Trait("Requirement", "US-22")]

// public class TieredFeeStrategyTests
// {
//     // amount, expected fee (2.00 up to and including 200.00, 4.00 above)
//     public static TheoryData<decimal, decimal> Quotes => new()
//     {
//         { 5.00m, 2.00m },
//         { 199.99m, 2.00m },
//         { 200.00m, 2.00m },   // the boundary belongs to the lower tier ("up to 200")
//         { 200.01m, 4.00m },   // one cent above the boundary
//         { 10000.00m, 4.00m }
//     };

//     private static TieredFeeStrategy InternetStrategy()
//     {
//         return new TieredFeeStrategy(
//         [
//             new FeeTier(200.00m, 2.00m),
//             new FeeTier(null, 4.00m)
//         ]);
//     }

//     [Theory]
//     [MemberData(nameof(Quotes))]
//     public void Picks_the_tier_that_contains_the_amount(decimal amount, decimal expectedFee)
//     {
//         Assert.Equal(expectedFee, InternetStrategy().Calculate(amount));
//     }

//     [Fact]
//     public void Supports_more_than_two_tiers()
//     {
//         TieredFeeStrategy strategy = new(
//         [
//             new FeeTier(100.00m, 1.00m),
//             new FeeTier(200.00m, 2.00m),
//             new FeeTier(null, 4.00m)
//         ]);

//         Assert.Equal(2.00m, strategy.Calculate(150.00m));
//     }

//     [Fact]
//     public void Rejects_a_zero_or_negative_amount()
//     {
//         Assert.Throws<ArgumentOutOfRangeException>(() => InternetStrategy().Calculate(0m));
//         Assert.Throws<ArgumentOutOfRangeException>(() => InternetStrategy().Calculate(-1m));
//     }

//     [Fact]
//     public void Rejects_an_empty_tier_list()
//     {
//         Assert.ThrowsAny<ArgumentException>(() => new TieredFeeStrategy([]));
//     }

//     [Fact]
//     public void Rejects_a_last_tier_that_has_an_upper_limit()
//     {
//         // An amount above 200.00 would match no tier.
//         Assert.ThrowsAny<ArgumentException>(() => new TieredFeeStrategy([new FeeTier(200.00m, 2.00m)]));
//     }

//     [Fact]
//     public void Rejects_an_open_ended_tier_that_is_not_last()
//     {
//         Assert.ThrowsAny<ArgumentException>(() => new TieredFeeStrategy(
//         [
//             new FeeTier(null, 2.00m),
//             new FeeTier(null, 4.00m)
//         ]));
//     }

//     [Fact]
//     public void Rejects_limits_that_are_not_strictly_ascending()
//     {
//         Assert.ThrowsAny<ArgumentException>(() => new TieredFeeStrategy(
//         [
//             new FeeTier(200.00m, 2.00m),
//             new FeeTier(100.00m, 3.00m),
//             new FeeTier(null, 4.00m)
//         ]));
//     }

//     [Fact]
//     public void Rejects_two_tiers_with_the_same_limit()
//     {
//         Assert.ThrowsAny<ArgumentException>(() => new TieredFeeStrategy(
//         [
//             new FeeTier(200.00m, 2.00m),
//             new FeeTier(200.00m, 3.00m),
//             new FeeTier(null, 4.00m)
//         ]));
//     }

//     [Fact]
//     public void Rejects_a_negative_tier_fee()
//     {
//         Assert.ThrowsAny<ArgumentException>(() => new TieredFeeStrategy([new FeeTier(null, -2.00m)]));
//     }

//     [Fact]
//     public void Rejects_a_tier_fee_with_more_than_two_decimals()
//     {
//         Assert.ThrowsAny<ArgumentException>(() => new TieredFeeStrategy([new FeeTier(null, 2.005m)]));
//     }
// }