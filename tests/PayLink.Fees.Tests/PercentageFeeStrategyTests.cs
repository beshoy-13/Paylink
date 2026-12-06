// namespace PayLink.Fees.Tests;

// [Trait("Requirement", "US-22")]
// public class PercentageFeeStrategyTests
// {
//     // amount, expected fee (rate 1.5%, minimum 1.00)
//     public static TheoryData<decimal, decimal> Quotes => new()
//     {
//         { 100.00m, 1.50m },     // plain 1.5%
//         { 10000.00m, 150.00m }, // largest allowed payment
//         { 80.00m, 1.20m },      // above the minimum, untouched by it
//         { 100.10m, 1.50m },     // 1.5015 rounds down to 1.50 (US-22)
//         { 71.00m, 1.07m },      // 1.065 is an exact tie: half away from zero gives 1.07 (half-to-even would give 1.06)
//         { 66.00m, 1.00m },      // 0.99 is below the minimum
//         { 50.00m, 1.00m },      // 0.75 is below the minimum (US-22)
//         { 33.33m, 1.00m },      // 0.49995 is below the minimum (US-22)
//         { 5.00m, 1.00m }        // smallest allowed payment: 0.075, minimum applies
//     };

//     public static TheoryData<decimal> NonPositiveAmounts => new()
//     {
//         0m,
//         -0.01m
//     };

//     [Theory]
//     [MemberData(nameof(Quotes))]
//     public void Calculates_one_and_a_half_percent_rounded_half_away_from_zero_with_a_minimum(decimal amount, decimal expectedFee)
//     {
//         PercentageFeeStrategy strategy = new(0.015m, 1.00m);

//         Assert.Equal(expectedFee, strategy.Calculate(amount));
//     }

//     [Theory]
//     [MemberData(nameof(NonPositiveAmounts))]
//     public void Rejects_a_zero_or_negative_amount(decimal amount)
//     {
//         PercentageFeeStrategy strategy = new(0.015m, 1.00m);

//         Assert.Throws<ArgumentOutOfRangeException>(() => strategy.Calculate(amount));
//     }

//     [Fact]
//     public void Rejects_a_rate_written_as_a_percentage_instead_of_a_fraction()
//     {
//         // 1.5 would mean 150%. The rate is a fraction: 1.5% is 0.015.
//         Assert.ThrowsAny<ArgumentException>(() => new PercentageFeeStrategy(1.5m, 1.00m));
//     }

//     [Fact]
//     public void Rejects_a_negative_rate()
//     {
//         Assert.ThrowsAny<ArgumentException>(() => new PercentageFeeStrategy(-0.015m, 1.00m));
//     }

//     [Fact]
//     public void Rejects_a_negative_minimum_fee()
//     {
//         Assert.ThrowsAny<ArgumentException>(() => new PercentageFeeStrategy(0.015m, -1.00m));
//     }

//     [Fact]
//     public void Rejects_a_minimum_fee_with_more_than_two_decimals()
//     {
//         Assert.ThrowsAny<ArgumentException>(() => new PercentageFeeStrategy(0.015m, 1.005m));
//     }
// }