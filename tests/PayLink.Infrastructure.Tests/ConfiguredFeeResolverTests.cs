using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using PayLink.Fees;
using PayLink.Infrastructure.Fees;
using PayLink.SharedKernel;

namespace PayLink.Infrastructure.Tests;

public class ConfiguredFeeStrategyResolverTests
{
    private static readonly Guid Service = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private static string Key(string name) => $"Fees:Services:{Service}:{name}";

    private static (IFeeCalculation Fees, IConfigurationRoot Configuration) Create(
        params (string Name, string Value)[] rule)
    {
        Dictionary<string, string?> values = new() { ["Fees:AgentCommissionRate"] = "0.40" };

        foreach ((string name, string value) in rule)
            values[Key(name)] = value;

        IConfigurationRoot configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();

        ServiceProvider provider = new ServiceCollection()
            .AddLogging()
            .AddSingleton<TimeProvider>(new FixedTimeProvider(new DateTimeOffset(2027, 1, 5, 12, 0, 0, TimeSpan.Zero)))
            .AddInfrastructure(configuration)
            .AddFeesModule(configuration)
            .BuildServiceProvider();

        return (provider.GetRequiredService<IFeeCalculation>(), configuration);
    }

    [Fact]
    public void Builds_a_fixed_rule_from_configuration()
    {
        var (fees, _) = Create(("Type", "Fixed"), ("Fee", "2.50"));

        Assert.Equal(Money.Of(2.50m), fees.CalculateFee(Service, Money.Of(350m)));
    }

    [Fact]
    public void Builds_a_percentage_rule_with_a_minimum()
    {
        var (fees, _) = Create(("Type", "Percentage"), ("Rate", "0.015"), ("MinimumFee", "1"));

        Assert.Equal(Money.Of(1.50m), fees.CalculateFee(Service, Money.Of(100m)));
        Assert.Equal(Money.Of(1.00m), fees.CalculateFee(Service, Money.Of(50m)));
    }

    [Fact]
    public void Builds_a_tiered_rule()
    {
        var (fees, _) = Create(("Type", "Tiered"), ("Tiers:0:UpTo", "200"), ("Tiers:0:Fee", "2"), ("Tiers:1:Fee", "4"));

        Assert.Equal(Money.Of(2m), fees.CalculateFee(Service, Money.Of(200m)));
        Assert.Equal(Money.Of(4m), fees.CalculateFee(Service, Money.Of(200.01m)));
    }

    [Fact]
    public void Applies_a_promotion_inside_its_dates()
    {
        var (fees, _) = Create(
            ("Type", "Fixed"), ("Fee", "2.50"),
            ("Promotion:Start", "2027-01-01"), ("Promotion:End", "2027-01-05"));

        Assert.Equal(Money.Zero, fees.CalculateFee(Service, Money.Of(350m)));
    }

    [Fact]
    public void Refuses_a_rule_with_a_missing_value()
    {
        Assert.Throws<InvalidOperationException>(() => Create(("Type", "Fixed")));
    }

    [Fact]
    public void Uses_a_changed_fee_without_a_restart()
    {
        var (fees, configuration) = Create(("Type", "Fixed"), ("Fee", "2.50"));

        configuration[Key("Fee")] = "3.00";
        configuration.Reload();

        Assert.Equal(Money.Of(3.00m), fees.CalculateFee(Service, Money.Of(350m)));
    }

    [Fact]
    public async Task Administration_update_is_used_by_the_next_inquiry()
    {
        var (fees, configuration) = Create(("Type", "Fixed"), ("Fee", "2.50"));
        IFeeConfigurationStore store = new ConfiguredFeeConfigurationStore(configuration);

        FeeConfigurationUpdateResult update =
            await store.UpdateFixedFeeAsync(Service, 3.00m);

        Assert.True(update.Succeeded);
        Assert.Equal(Money.Of(3.00m), fees.CalculateFee(Service, Money.Of(350m)));
    }

    [Fact]
    public void Keeps_the_old_rules_when_the_new_ones_are_invalid()
    {
        var (fees, configuration) = Create(("Type", "Fixed"), ("Fee", "2.50"));

        configuration[Key("Fee")] = "-1";
        configuration.Reload();

        Assert.Equal(Money.Of(2.50m), fees.CalculateFee(Service, Money.Of(350m)));
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}