using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace PayLink.BillerIntegration.Tests;

public class BillerIntegrationModuleTests
{
    [Fact]
    public void AddBillerIntegration_RegistersEveryBillerFromConfiguration()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Billers:ElectroCo:BaseUrl"] = "http://electroco",
                ["Billers:AquaCo:BaseUrl"] = "http://aquaco",
                ["Billers:TopUpNet:BaseUrl"] = "http://topupnet",
                ["Billers:TopUpNet:IntegrationId"] = "e0000000-0000-0000-0000-000000000003"
            })
            .Build();
        ServiceCollection services = new();

        services.AddBillerIntegration(configuration);

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        IBillerAdapterFactory factory = scope.ServiceProvider.GetRequiredService<IBillerAdapterFactory>();
        Assert.IsType<ElectroCoAdapter>(factory.Create("ELECTROCO"));
        Assert.IsType<AquaCoAdapter>(factory.Create("AQUACO"));
        Assert.IsType<TopUpNetAdapter>(factory.Create("TOPUPNET"));
    }

    [Fact]
    public void AddBillerIntegration_MissingBaseUrl_Throws()
    {
        IConfiguration configuration = new ConfigurationBuilder().Build();

        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddBillerIntegration(configuration));
    }

    [Fact]
    public void AddBillerIntegration_InvalidTopUpNetIntegrationId_Throws()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Billers:ElectroCo:BaseUrl"] = "http://electroco",
                ["Billers:AquaCo:BaseUrl"] = "http://aquaco",
                ["Billers:TopUpNet:BaseUrl"] = "http://topupnet",
                ["Billers:TopUpNet:IntegrationId"] = "not-a-guid"
            })
            .Build();

        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddBillerIntegration(configuration));
    }
}