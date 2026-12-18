using PayLink.Payments;
using PayLink.SharedKernel;

namespace PayLink.Catalog.Tests;

public class BillerCatalogTests
{
    private static readonly Guid ElectricityId = Guid.Parse("f0000000-0000-0000-0000-000000000001");
    private static readonly Guid WaterId = Guid.Parse("f0000000-0000-0000-0000-000000000002");

    [Fact]
    public void ListPayable_HidesDisabledBillersAndServices()
    {
        BillerCatalog catalog = new([
            NewBiller("ELECTROCO", true, NewService(ElectricityId, "ELECTRICITY", true), NewService(Guid.NewGuid(), "OLD", false)),
            NewBiller("AQUACO", false, NewService(WaterId, "WATER", true))
        ]);

        IReadOnlyList<Biller> payable = catalog.ListPayable();

        Biller biller = Assert.Single(payable);
        Assert.Equal("ELECTROCO", biller.Code);
        BillerService service = Assert.Single(biller.Services);
        Assert.Equal("ELECTRICITY", service.Code);
    }

    [Fact]
    public void ListPayable_ExposesRequiredFields()
    {
        BillerCatalog catalog = new([NewBiller("ELECTROCO", true, NewService(ElectricityId, "ELECTRICITY", true))]);

        BillerService service = Assert.Single(Assert.Single(catalog.ListPayable()).Services);

        Assert.Equal("meterNumber", Assert.Single(service.RequiredFields).Name);
    }

    [Fact]
    public async Task FindServiceAsync_KnownService_ReturnsBillerCodeServiceCodeAndLimits()
    {
        IBillerCatalog port = new BillerCatalogAdapter(
            new BillerCatalog([NewBiller("ELECTROCO", true, NewService(ElectricityId, "ELECTRICITY", true))]));

        BillerServiceInfo? info = await port.FindServiceAsync(ElectricityId);

        Assert.NotNull(info);
        Assert.Equal("ELECTROCO", info.BillerCode);
        Assert.Equal("ELECTRICITY", info.ServiceCode);
        Assert.Equal(Money.Of(1m), info.MinAmount);
        Assert.Equal(Money.Of(10000m), info.MaxAmount);
        Assert.True(info.IsActive);
    }

    [Fact]
    public async Task FindServiceAsync_UnknownService_ReturnsNull()
    {
        IBillerCatalog port = new BillerCatalogAdapter(
            new BillerCatalog([NewBiller("ELECTROCO", true, NewService(ElectricityId, "ELECTRICITY", true))]));

        BillerServiceInfo? info = await port.FindServiceAsync(Guid.NewGuid());

        Assert.Null(info);
    }

    [Fact]
    public async Task FindServiceAsync_DisabledService_IsNotActive()
    {
        IBillerCatalog port = new BillerCatalogAdapter(
            new BillerCatalog([NewBiller("ELECTROCO", true, NewService(ElectricityId, "ELECTRICITY", false))]));

        BillerServiceInfo? info = await port.FindServiceAsync(ElectricityId);

        Assert.NotNull(info);
        Assert.False(info.IsActive);
    }

    [Fact]
    public async Task FindServiceAsync_ServiceOfDisabledBiller_IsNotActive()
    {
        IBillerCatalog port = new BillerCatalogAdapter(
            new BillerCatalog([NewBiller("AQUACO", false, NewService(WaterId, "WATER", true))]));

        BillerServiceInfo? info = await port.FindServiceAsync(WaterId);

        Assert.NotNull(info);
        Assert.False(info.IsActive);
    }

    private static Biller NewBiller(string code, bool isActive, params BillerService[] services) =>
        new(Guid.NewGuid(), code, code, isActive, services);

    private static BillerService NewService(Guid id, string code, bool isActive) =>
        new(id, code, code, Money.Of(1m), Money.Of(10000m), isActive, [new RequiredField("meterNumber", "string")]);
}