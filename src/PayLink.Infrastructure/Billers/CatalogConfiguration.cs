using Microsoft.Extensions.Configuration;

using PayLink.Catalog;
using PayLink.SharedKernel;

namespace PayLink.Infrastructure.Billers;

internal static class CatalogConfiguration
{
    public static BillerCatalog Load(IConfiguration configuration)
    {
        CatalogOptions options = configuration.GetSection("Catalog").Get<CatalogOptions>() ?? new CatalogOptions();

        return new BillerCatalog(options.Billers.Select(ToBiller));
    }

    private static Biller ToBiller(BillerOptions biller) =>
        new(biller.Id, biller.Code, biller.Name, biller.IsActive, biller.Services.Select(ToService).ToList());

    private static BillerService ToService(ServiceOptions service) =>
        new(
            service.Id,
            service.Code,
            service.Name,
            Money.Of(service.MinAmount),
            Money.Of(service.MaxAmount),
            service.IsActive,
            service.RequiredFields.Select(field => new RequiredField(field.Name, field.DataType)).ToList());

    private sealed class CatalogOptions
    {
        public List<BillerOptions> Billers { get; set; } = [];
    }

    private sealed class BillerOptions
    {
        public Guid Id { get; set; }

        public string Code { get; set; } = "";

        public string Name { get; set; } = "";

        public bool IsActive { get; set; } = true;

        public List<ServiceOptions> Services { get; set; } = [];
    }

    private sealed class ServiceOptions
    {
        public Guid Id { get; set; }

        public string Code { get; set; } = "";

        public string Name { get; set; } = "";

        public decimal MinAmount { get; set; }

        public decimal MaxAmount { get; set; }

        public bool IsActive { get; set; } = true;

        public List<FieldOptions> RequiredFields { get; set; } = [];
    }

    private sealed class FieldOptions
    {
        public string Name { get; set; } = "";

        public string DataType { get; set; } = "string";
    }
}