using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using PayLink.SharedKernel;

namespace PayLink.BillerIntegration.Tests;

public class NewBillerIntegrationTests
{
    [Fact]
    public async Task NewBiller_NeedsOnlyAnAdapterAndConfiguration_AndIsReachableThroughTheFactory()
    {
        ServiceCollection services = new();
        services.AddBillerIntegration(Configuration());
        services.AddTransient<IBillerAdapter, FiberNetAdapter>();

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        IBillerAdapterFactory factory = scope.ServiceProvider.GetRequiredService<IBillerAdapterFactory>();

        IBillerAdapter adapter = factory.Create("FIBERNET");
        BillerPaymentResult result = await adapter.PayAsync(new BillerPaymentRequest(
            "PAY-1",
            "BROADBAND",
            Money.Of(50m),
            new Dictionary<string, string>()));

        Assert.IsType<FiberNetAdapter>(adapter);
        Assert.Equal(BillerPaymentStatus.Succeeded, result.Status);
        Assert.Equal("FN-1", result.BillerReference);
    }

    [Fact]
    public void NewBiller_DoesNotChangeTheExistingBillers()
    {
        ServiceCollection services = new();
        services.AddBillerIntegration(Configuration());
        services.AddTransient<IBillerAdapter, FiberNetAdapter>();

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        IBillerAdapterFactory factory = scope.ServiceProvider.GetRequiredService<IBillerAdapterFactory>();

        Assert.IsType<ElectroCoAdapter>(factory.Create("ELECTROCO"));
        Assert.IsType<AquaCoAdapter>(factory.Create("AQUACO"));
        Assert.IsType<TopUpNetAdapter>(factory.Create("TOPUPNET"));
    }

    private static IConfiguration Configuration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Billers:ElectroCo:BaseUrl"] = "http://electroco",
                ["Billers:AquaCo:BaseUrl"] = "http://aquaco",
                ["Billers:TopUpNet:BaseUrl"] = "http://topupnet",
                ["Billers:TopUpNet:IntegrationId"] = "e0000000-0000-0000-0000-000000000003"
            })
            .Build();

    private sealed class FiberNetAdapter : IBillerAdapter
    {
        public string BillerCode => "FIBERNET";

        public Task<BillInquiryResult> InquireAsync(BillInquiryRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new BillInquiryResult(true, Money.Of(50m), null));

        public Task<BillerPaymentResult> PayAsync(BillerPaymentRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new BillerPaymentResult(BillerPaymentStatus.Succeeded, "FN-1", null));

        public Task<BillerPaymentResult> GetStatusAsync(string paymentReference, CancellationToken cancellationToken = default) =>
            Task.FromResult(new BillerPaymentResult(BillerPaymentStatus.Succeeded, "FN-1", null));
    }
}