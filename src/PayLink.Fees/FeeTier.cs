namespace PayLink.Fees;

/// <summary>One band of a tiered fee. <paramref name="UpTo"/> is inclusive; <c>null</c> means "no upper limit".</summary>
public sealed record FeeTier(decimal? UpTo, decimal Fee);