using PayLink.Payments;

namespace PayLink.Payments.Tests;

public class PaymentRecoveryOptionsTests
{
    [Fact]
    public void Validate_DefaultOptions_AreValid()
    {
        var recovery = new PaymentRecoveryOptions();
        var processing = new PaymentProcessingOptions();

        recovery.Validate(processing);
    }

    [Fact]
    public void Validate_LeaseEqualToBillerTimeout_Throws()
    {
        var recovery = new PaymentRecoveryOptions
        {
            LeaseDuration = TimeSpan.FromSeconds(10)
        };
        var processing = new PaymentProcessingOptions
        {
            BillerTimeout = TimeSpan.FromSeconds(10)
        };

        Assert.Throws<ArgumentOutOfRangeException>(() => recovery.Validate(processing));
    }

    [Fact]
    public void Validate_LeaseShorterThanBillerTimeout_Throws()
    {
        var recovery = new PaymentRecoveryOptions
        {
            LeaseDuration = TimeSpan.FromSeconds(5)
        };
        var processing = new PaymentProcessingOptions
        {
            BillerTimeout = TimeSpan.FromSeconds(10)
        };

        Assert.Throws<ArgumentOutOfRangeException>(() => recovery.Validate(processing));
    }

    [Fact]
    public void Validate_LeaseWithinSafetyMarginOfBillerTimeout_Throws()
    {
        var recovery = new PaymentRecoveryOptions
        {
            LeaseDuration = TimeSpan.FromSeconds(11)
        };
        var processing = new PaymentProcessingOptions
        {
            BillerTimeout = TimeSpan.FromSeconds(10)
        };

        Assert.Throws<ArgumentOutOfRangeException>(() => recovery.Validate(processing));
    }

    [Fact]
    public void Validate_LeaseAtBillerTimeoutPlusMargin_IsValid()
    {
        var recovery = new PaymentRecoveryOptions
        {
            LeaseDuration = TimeSpan.FromSeconds(10) + PaymentRecoveryOptions.MinimumLeaseMargin
        };
        var processing = new PaymentProcessingOptions
        {
            BillerTimeout = TimeSpan.FromSeconds(10)
        };

        recovery.Validate(processing);
    }

    [Theory]
    [MemberData(nameof(InvalidRecoveryOptions))]
    public void Validate_InvalidOrNonPositiveValues_Throw(Action<PaymentRecoveryOptions> configure)
    {
        var recovery = new PaymentRecoveryOptions();
        configure(recovery);

        Assert.Throws<ArgumentOutOfRangeException>(
            () => recovery.Validate(new PaymentProcessingOptions()));
    }

    public static TheoryData<Action<PaymentRecoveryOptions>> InvalidRecoveryOptions => new()
    {
        options => options.LeaseDuration = TimeSpan.Zero,
        options => options.LeaseDuration = TimeSpan.FromSeconds(-1),
        options => options.BatchSize = 0,
        options => options.BatchSize = -1,
        options => options.SweepInterval = TimeSpan.Zero,
        options => options.ReleaseRetryDelay = TimeSpan.Zero,
        options => options.MaxReleaseAttempts = 0
    };

    [Fact]
    public void Validate_NonPositiveBillerTimeout_Throws()
    {
        var recovery = new PaymentRecoveryOptions();
        var processing = new PaymentProcessingOptions
        {
            BillerTimeout = TimeSpan.Zero
        };

        Assert.Throws<ArgumentOutOfRangeException>(() => recovery.Validate(processing));
    }
}