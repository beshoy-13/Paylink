using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using PayLink.Infrastructure.Billers;
using PayLink.Payments;
using PayLink.SharedKernel;

namespace PayLink.Infrastructure.Tests;

public class CatalogRegistrationTests
{
    private static readonly Guid ServiceId = Guid.Parse("f0000000-0000-0000-0000-000000000001");

    [Fact]
    public async Task AddBillerCatalog_ReadsBillersFromConfiguration()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Catalog:Billers:0:Id"] = "e0000000-0000-0000-0000-000000000001",
                ["Catalog:Billers:0:Code"] = "ELECTROCO",
                ["Catalog:Billers:0:Name"] = "ElectroCo",
                ["Catalog:Billers:0:IsActive"] = "true",
                ["Catalog:Billers:0:Services:0:Id"] = ServiceId.ToString(),
                ["Catalog:Billers:0:Services:0:Code"] = "ELECTRICITY",
                ["Catalog:Billers:0:Services:0:Name"] = "Electricity bill",
                ["Catalog:Billers:0:Services:0:MinAmount"] = "1",
                ["Catalog:Billers:0:Services:0:MaxAmount"] = "10000",
                ["Catalog:Billers:0:Services:0:IsActive"] = "true"
            })
            .Build();
        using ServiceProvider provider = new ServiceCollection().AddBillerCatalog(configuration).BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        BillerServiceInfo? info = await scope.ServiceProvider.GetRequiredService<IBillerCatalog>().FindServiceAsync(ServiceId);

        Assert.NotNull(info);
        Assert.Equal("ELECTROCO", info.BillerCode);
        Assert.Equal("ELECTRICITY", info.ServiceCode);
        Assert.Equal(Money.Of(10000m), info.MaxAmount);
        Assert.True(info.IsActive);
    }

    [Fact]
    public async Task AddBillerCatalog_NoCatalogSection_FindsNothing()
    {
        IConfiguration configuration = new ConfigurationBuilder().Build();
        using ServiceProvider provider = new ServiceCollection().AddBillerCatalog(configuration).BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        BillerServiceInfo? info = await scope.ServiceProvider.GetRequiredService<IBillerCatalog>().FindServiceAsync(ServiceId);

        Assert.Null(info);
    }
}