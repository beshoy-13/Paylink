// namespace PayLink.Fees.Tests;

// [Trait("Requirement", "US-22")]

// public class PromotionFeeStrategyTests
// {
//     // Egypt is UTC+2 in winter. A fixed offset keeps the test independent of the machine's tz database.
//     private static readonly TimeZoneInfo Cairo =
//         TimeZoneInfo.CreateCustomTimeZone("cairo-test", TimeSpan.FromHours(2), "Cairo test", "Cairo test");

//     private static readonly DateOnly Start = new(2026, 12, 10);
//     private static readonly DateOnly End = new(2026, 12, 20);

//     // The clock instant in UTC, and the fee expected for the promotion 10 Dec to 20 Dec (Cairo calendar days).
//     public static TheoryData<DateTimeOffset, decimal> Instants => new()
//     {
//         { Utc(2026, 12, 15, 10, 0, 0), 0.00m },  // middle of the promotion
//         { Utc(2026, 12, 9, 22, 0, 0), 0.00m },   // 00:00 Cairo on the start day (it is still 9 Dec in UTC)
//         { Utc(2026, 12, 9, 21, 59, 59), 2.50m }, // 23:59:59 Cairo the day before the start
//         { Utc(2026, 12, 20, 21, 59, 59), 0.00m },// 23:59:59 Cairo on the end day: the end date is inclusive
//         { Utc(2026, 12, 20, 22, 0, 0), 2.50m }   // 00:00 Cairo the day after the end: normal fee (US-22)
//     };

//     private static DateTimeOffset Utc(int year, int month, int day, int hour, int minute, int second)
//     {
//         return new DateTimeOffset(year, month, day, hour, minute, second, TimeSpan.Zero);
//     }

//     private static PromotionFeeStrategy CreateStrategy(DateTimeOffset utcNow)
//     {
//         return new PromotionFeeStrategy(new FixedFeeStrategy(2.50m), Start, End, new FixedTimeProvider(utcNow), Cairo);
//     }

//     [Theory]
//     [MemberData(nameof(Instants))]
//     public void Charges_nothing_during_the_promotion_and_the_regular_fee_otherwise(DateTimeOffset utcNow, decimal expectedFee)
//     {
//         Assert.Equal(expectedFee, CreateStrategy(utcNow).Calculate(350.00m));
//     }

//     [Fact]
//     public void Uses_the_regular_strategy_rules_outside_the_promotion()
//     {
//         PromotionFeeStrategy strategy = new(
//             new PercentageFeeStrategy(0.015m, 1.00m),
//             Start,
//             End,
//             new FixedTimeProvider(Utc(2026, 12, 25, 10, 0, 0)),
//             Cairo);

//         Assert.Equal(1.50m, strategy.Calculate(100.00m));
//     }

//     [Fact]
//     public void Still_rejects_an_invalid_amount_during_the_promotion()
//     {
//         PromotionFeeStrategy strategy = CreateStrategy(Utc(2026, 12, 15, 10, 0, 0));

//         Assert.Throws<ArgumentOutOfRangeException>(() => strategy.Calculate(0m));
//     }

//     [Fact]
//     public void Accepts_a_one_day_promotion()
//     {
//         PromotionFeeStrategy strategy = new(
//             new FixedFeeStrategy(2.50m),
//             Start,
//             Start,
//             new FixedTimeProvider(Utc(2026, 12, 10, 10, 0, 0)),
//             Cairo);

//         Assert.Equal(0.00m, strategy.Calculate(350.00m));
//     }

//     [Fact]
//     public void Rejects_an_end_date_before_the_start_date()
//     {
//         Assert.ThrowsAny<ArgumentException>(() => new PromotionFeeStrategy(
//             new FixedFeeStrategy(2.50m),
//             End,
//             Start,
//             new FixedTimeProvider(Utc(2026, 12, 15, 10, 0, 0)),
//             Cairo));
//     }
// }