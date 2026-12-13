namespace PayLink.Catalog;

/// <summary>Read side of the biller catalog, owned by the Catalog module.</summary>
public interface IBillerCatalog
{
    /// <summary>Returns null when the service does not exist.</summary>
    Task<BillerService?> FindServiceAsync(
        Guid billerServiceId,
        CancellationToken cancellationToken = default);
}