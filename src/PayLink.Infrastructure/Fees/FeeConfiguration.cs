namespace PayLink.Infrastructure.Fees;

internal sealed class FeeConfiguration
{
    private FeeConfiguration()
    {
    }

    public FeeConfiguration(Guid billerServiceId, decimal fixedFee, DateTimeOffset now)
    {
        BillerServiceId = billerServiceId;
        FixedFee = fixedFee;
        CreatedAt = now;
        UpdatedAt = now;
        Version = 1;
    }

    public Guid BillerServiceId { get; private set; }
    public decimal FixedFee { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public int Version { get; private set; }

    public void UpdateFee(decimal fixedFee, DateTimeOffset now)
    {
        FixedFee = fixedFee;
        UpdatedAt = now;
        Version++;
    }
}