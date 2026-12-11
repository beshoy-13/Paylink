namespace PayLink.Fees;

using PayLink.SharedKernel;

/// <summary>
///  One band of a tiered fee.UpTo is inclusive; null means no upper limit.
/// </summary>
public sealed record FeeTier(Money? UpTo, Money Fee);