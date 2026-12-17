//skeleton bardooo
using PayLink.Payments;

namespace PayLink.Catalog;

public sealed class BillerCatalogAdapter(BillerCatalog catalog) : IBillerCatalog
{
    public Task<BillerServiceInfo?> FindServiceAsync(Guid billerServiceId, CancellationToken cancellationToken = default)
    {
        throw new NotImplementedException();
    }
}