using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace PayLink.BillerIntegration.Tests;

public class BillerIntegrationModuleTests
{
    [Fact]
    public void AddBillerIntegration_RegistersElectroCoFromConfiguration()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Billers:ElectroCo:BaseUrl"] = "http://electroco" })
            .Build();
        ServiceCollection services = new();

        services.AddBillerIntegration(configuration);

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        IBillerAdapter adapter = scope.ServiceProvider.GetRequiredService<IBillerAdapterFactory>().Create("ELECTROCO");
        Assert.IsType<ElectroCoAdapter>(adapter);
    }

    [Fact]
    public void AddBillerIntegration_MissingBaseUrl_Throws()
    {
        IConfiguration configuration = new ConfigurationBuilder().Build();

        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddBillerIntegration(configuration));
    }
}