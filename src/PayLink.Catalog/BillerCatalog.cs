//skeleton bardo
namespace PayLink.Catalog;

public sealed class BillerCatalog(IEnumerable<Biller> billers)
{
    public IReadOnlyList<Biller> ListPayable()
    {
        throw new NotImplementedException();
    }

    public (Biller Biller, BillerService Service)? Find(Guid serviceId)
    {
        throw new NotImplementedException();
    }
}