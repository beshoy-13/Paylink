using PayLink.Payments;

namespace PayLink.Catalog;

public sealed class BillerCatalogAdapter(BillerCatalog catalog) : IBillerCatalog
{
    public Task<BillerServiceInfo?> FindServiceAsync(Guid billerServiceId, CancellationToken cancellationToken = default)
    {
        (Biller Biller, BillerService Service)? found = catalog.Find(billerServiceId);

        if (found is null)
        {
            return Task.FromResult<BillerServiceInfo?>(null);
        }

        (Biller biller, BillerService service) = found.Value;

        return Task.FromResult<BillerServiceInfo?>(new BillerServiceInfo(
            service.Id,
            biller.Code,
            service.Code,
            biller.IsActive && service.IsActive,
            service.MinAmount,
            service.MaxAmount,
            service.RequiredFields
                .Select(field => new BillerRequiredField(field.Name, field.DataType))
                .ToList()));
    }
}