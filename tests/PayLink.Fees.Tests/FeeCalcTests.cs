// namespace PayLink.Fees.Tests;

// public class FeeCalculatorTests
// {
//     private static readonly Guid ElectricityService = Guid.Parse("11111111-1111-1111-1111-111111111111");

//     // fee, expected agent commission (40% of the fee)
//     public static TheoryData<decimal, decimal> Commissions => new()
//     {
//         { 2.50m, 1.00m },  // the brief's example (US-20)
//         { 1.50m, 0.60m },
//         { 1.00m, 0.40m },
//         { 4.00m, 1.60m },
//         { 0.00m, 0.00m },  // a promotion makes the fee 0, so the commission is 0 (US-23)
//         { 0.01m, 0.00m },  // 0.004 rounds down
//         { 0.03m, 0.01m }   // 0.012 rounds down to 0.01
//     };

//     private static FeeCalculator CreateCalculator()
//     {
//         FakeFeeStrategyResolver resolver = new();
//         resolver.Add(ElectricityService, new FixedFeeStrategy(2.50m));

//         return new FeeCalculator(resolver, 0.40m);
//     }


//     [Trait("Requirement", "US-22")]
//     [Fact]
//     public void Calculates_the_fee_with_the_strategy_configured_for_the_biller_service()
//     {
//         Assert.Equal(2.50m, CreateCalculator().CalculateFee(ElectricityService, 350.00m));
//     }

//     [Trait("Requirement", "US-22")]
//     [Fact]
//     public void Throws_when_no_fee_rule_exists_for_the_biller_service()
//     {
//         Guid unknownService = Guid.NewGuid();

//         FeeRuleNotFoundException exception = Assert.Throws<FeeRuleNotFoundException>(
//             () => CreateCalculator().CalculateFee(unknownService, 350.00m));

//         Assert.Equal(unknownService, exception.BillerServiceId);
//     }

//     [Fact]
//     public void Rejects_a_zero_or_negative_amount_before_looking_up_a_rule()
//     {
//         Assert.Throws<ArgumentOutOfRangeException>(() => CreateCalculator().CalculateFee(Guid.NewGuid(), 0m));
//         Assert.Throws<ArgumentOutOfRangeException>(() => CreateCalculator().CalculateFee(Guid.NewGuid(), -1m));
//     }

//     [Trait("Requirement", "US-20")]
//     [Trait("Requirement", "US-23")]
//     [Theory]
//     [MemberData(nameof(Commissions))]
//     public void Calculates_the_agent_commission_as_forty_percent_of_the_fee(decimal fee, decimal expectedCommission)
//     {
//         Assert.Equal(expectedCommission, CreateCalculator().CalculateAgentCommission(fee));
//     }

//     [Trait("Requirement", "US-23")]
//     [Fact]
//     public void Rejects_a_negative_fee_when_calculating_the_commission()
//     {
//         Assert.Throws<ArgumentOutOfRangeException>(() => CreateCalculator().CalculateAgentCommission(-0.01m));
//     }

//     [Trait("Requirement", "US-23")]

//     [Fact]
//     public void Rejects_a_commission_rate_above_one()
//     {
//         Assert.ThrowsAny<ArgumentException>(() => new FeeCalculator(new FakeFeeStrategyResolver(), 40m));
//     }

//     [Trait("Requirement", "US-23")]

//     [Fact]
//     public void Rejects_a_negative_commission_rate()
//     {
//         Assert.ThrowsAny<ArgumentException>(() => new FeeCalculator(new FakeFeeStrategyResolver(), -0.40m));
//     }

//     private sealed class FakeFeeStrategyResolver : IFeeStrategyResolver
//     {
//         private readonly Dictionary<Guid, IFeeStrategy> _strategies = new();

//         public void Add(Guid billerServiceId, IFeeStrategy strategy)
//         {
//             _strategies[billerServiceId] = strategy;
//         }

//         public IFeeStrategy? Resolve(Guid billerServiceId)
//         {
//             _strategies.TryGetValue(billerServiceId, out IFeeStrategy? strategy);
//             return strategy;
//         }
//     }
// }