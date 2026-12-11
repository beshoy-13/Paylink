namespace PayLink.Fees;

public sealed class FeeRuleNotFoundException : Exception
{
    public FeeRuleNotFoundException(Guid billerServiceId)
        : base($"No fee rule is configured for biller service {billerServiceId}.")
    {
        BillerServiceId = billerServiceId;
    }

    public Guid BillerServiceId { get; }
}