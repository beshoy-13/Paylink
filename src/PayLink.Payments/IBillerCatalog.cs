using PayLink.SharedKernel;

namespace PayLink.Payments;

/// <summary>
/// The part of the biller catalog the payment flow needs before it moves money.
/// The Catalog module owns the data; the Payments flow depends only on this
/// port so the catalog implementation stays replaceable.
/// </summary>
public interface IBillerCatalog
{
    /// <returns>The service, or <c>null</c> when it does not exist.</returns>
    Task<BillerServiceInfo?> FindServiceAsync(
        Guid billerServiceId,
        CancellationToken cancellationToken = default);
}

/// <summary>One required field declared by the catalog for a biller service.</summary>
public sealed record BillerRequiredField(string Name, string DataType);

/// <summary>One payable biller service and its active/payment-range rules.</summary>
public sealed record BillerServiceInfo(
    Guid Id,
    string BillerCode,
    string ServiceCode,
    bool IsActive,
    Money MinAmount,
    Money MaxAmount,
    IReadOnlyList<BillerRequiredField>? RequiredFields = null);