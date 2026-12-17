namespace PayLink.Catalog;

public sealed class BillerCatalog
{
    private readonly List<Biller> _billers;
    private readonly Dictionary<Guid, (Biller Biller, BillerService Service)> _services;

    public BillerCatalog(IEnumerable<Biller> billers)
    {
        _billers = billers.ToList();
        _services = _billers
            .SelectMany(biller => biller.Services.Select(service => (Biller: biller, Service: service)))
            .ToDictionary(entry => entry.Service.Id);
    }

    public IReadOnlyList<Biller> ListPayable() =>
        _billers
            .Where(biller => biller.IsActive)
            .Select(biller => biller with { Services = biller.Services.Where(service => service.IsActive).ToList() })
            .Where(biller => biller.Services.Count > 0)
            .ToList();

    public (Biller Biller, BillerService Service)? Find(Guid serviceId) =>
        _services.TryGetValue(serviceId, out (Biller Biller, BillerService Service) entry) ? entry : null;
}