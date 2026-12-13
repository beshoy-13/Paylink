using PayLink.SharedKernel;

namespace PayLink.Catalog;

/// <summary>
/// One payable biller service. The payment flow reads it before funds move.
/// </summary>
public sealed record BillerService(
    Guid Id,
    string BillerCode,
    string ServiceCode,
    bool IsActive,
    Money MinAmount,
    Money MaxAmount);