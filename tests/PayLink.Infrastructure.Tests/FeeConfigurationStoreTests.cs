using Microsoft.Extensions.Configuration;

using PayLink.Fees;
using PayLink.Infrastructure.Fees;

namespace PayLink.Infrastructure.Tests;

public sealed class FeeConfigurationStoreTests
{
    private static readonly Guid Service =
        Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Fact]
    public async Task Updates_a_fixed_fee()
    {
        IConfigurationRoot configuration = CreateConfiguration("2.50");
        IFeeConfigurationStore store =
            new ConfiguredFeeConfigurationStore(configuration);

        FeeConfigurationUpdateResult result =
            await store.UpdateFixedFeeAsync(
                Service,
                3.00m);

        Assert.True(result.Succeeded);
        Assert.Equal(2.50m, result.OldFee);
        Assert.Equal(3.00m, result.NewFee);
        Assert.Equal("3.00", configuration[$"Fees:Services:{Service}:Fee"]);
    }

    [Fact]
    public async Task Rejects_a_negative_fee_without_changing_or_auditing()
    {
        IConfigurationRoot configuration = CreateConfiguration("2.50");
        IFeeConfigurationStore store =
            new ConfiguredFeeConfigurationStore(configuration);

        FeeConfigurationUpdateResult result =
            await store.UpdateFixedFeeAsync(
                Service,
                -1m);

        Assert.False(result.Succeeded);
        Assert.Equal("2.50", configuration[$"Fees:Services:{Service}:Fee"]);
    }

    [Fact]
    public async Task Rejects_a_non_numeric_existing_fee_without_changing()
    {
        IConfigurationRoot configuration = CreateConfiguration("not-a-number");
        IFeeConfigurationStore store =
            new ConfiguredFeeConfigurationStore(configuration);

        FeeConfigurationUpdateResult result =
            await store.UpdateFixedFeeAsync(
                Service,
                3m);

        Assert.False(result.Succeeded);
        Assert.Equal("not-a-number", configuration[$"Fees:Services:{Service}:Fee"]);
    }

    private static IConfigurationRoot CreateConfiguration(string fee)
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"Fees:Services:{Service}:Type"] = "Fixed",
                [$"Fees:Services:{Service}:Fee"] = fee
            })
            .Build();
    }
}
