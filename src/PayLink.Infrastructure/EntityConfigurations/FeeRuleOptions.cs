namespace PayLink.Infrastructure.Fees;

using PayLink.Fees;

// configuration dto file

// The shape of one entry under "Fees:Services" in configuration (decision 6).
// Values are nullable so that a forgotten one is rejected instead of silently becoming 0.
internal sealed class FeeRuleOptions
{
    public string? Type { get; set; }          // Fixed, Percentage or Tiered
    public decimal? Fee { get; set; }          // Fixed
    public decimal? Rate { get; set; }         // Percentage, as a fraction: 1.5% is 0.015
    public decimal? MinimumFee { get; set; }   // Percentage
    public List<FeeTierOptions>? Tiers { get; set; }
    public PromotionOptions? Promotion { get; set; }
}

internal sealed class FeeTierOptions
{
    public decimal? UpTo { get; set; }         // Left out on the last tier
    public decimal? Fee { get; set; }
}

internal sealed class PromotionOptions
{
    public DateOnly? Start { get; set; }
    public DateOnly? End { get; set; }
}