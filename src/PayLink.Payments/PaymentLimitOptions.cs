namespace PayLink.Payments;

public sealed class PaymentLimitOptions
{
    public decimal BasicDailyLimit { get; set; } = 5_000m;
    public decimal VerifiedDailyLimit { get; set; } = 30_000m;
    public decimal MinimumSinglePayment { get; set; } = 5m;
    public decimal MaximumSinglePayment { get; set; } = 10_000m;
    public int VelocityPaymentCount { get; } = 5;
    public TimeSpan VelocityWindow { get; } = TimeSpan.FromSeconds(60);
    public TimeSpan VelocityBlockDuration { get; } = TimeSpan.FromMinutes(10);
}