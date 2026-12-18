using PayLink.Accounts;
using PayLink.Payments;
using PayLink.SharedKernel;

namespace PayLink.Fraud.Tests;

public sealed class FraudAssessmentTests
{
    private static readonly Guid AccountId =
        Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Theory]
    [InlineData(VerificationLevel.Basic, 4700, 300, true)]
    [InlineData(VerificationLevel.Basic, 4800, 300, false)]
    [InlineData(VerificationLevel.Verified, 29700, 300, true)]
    [InlineData(VerificationLevel.Verified, 29800, 300, false)]
    [InlineData(VerificationLevel.Verified, 29800, 300.01, false)]
    public async Task DailyLimit_Boundaries(
        VerificationLevel level,
        decimal spent,
        decimal attempt,
        bool allowed)
    {
        var (assessment, store) = Create(level);
        store.RecordPayment(new FraudPaymentActivity(
            AccountId,
            Money.Of(spent),
            PaymentStatus.Completed,
            DateTimeOffset.Parse("2026-12-17T08:00:00+00:00")));

        var decision = await assessment.EvaluateAsync(
            new FraudAssessmentRequest(
                AccountId,
                null,
                Guid.NewGuid(),
                Money.Of(attempt),
                DateTimeOffset.UtcNow));

        Assert.Equal(allowed, decision.Allowed);
        if (!allowed)
            Assert.Contains("daily limit", decision.Reason);
    }

    [Fact]
    public async Task MinimumAndMaximumPaymentLimits_AreRejected()
    {
        var (assessment, _) = Create(VerificationLevel.Verified);

        var exactMinimum = await assessment.EvaluateAsync(CreateRequest(Money.Of(5m)));
        var exactMaximum = await assessment.EvaluateAsync(CreateRequest(Money.Of(10000m)));
        var below = await assessment.EvaluateAsync(CreateRequest(Money.Of(4.99m)));
        var above = await assessment.EvaluateAsync(CreateRequest(Money.Of(10000.01m)));

        Assert.True(exactMinimum.Allowed);
        Assert.True(exactMaximum.Allowed);
        Assert.False(below.Allowed);
        Assert.Contains("below", below.Reason);
        Assert.False(above.Allowed);
        Assert.Contains("above", above.Reason);
    }

    [Fact]
    public async Task MoreThanFivePaymentsIn60Seconds_BlocksFor10Minutes()
    {
        var clock = new MutableTimeProvider(
            new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero));
        var store = new InMemoryFraudActivityStore();
        store.SetAccount(AccountId, VerificationLevel.Basic);
        var assessment = new FraudAssessment(
            store,
            new PaymentLimitOptions(),
            new FraudRuntimeState(),
            clock);

        for (var i = 0; i < 5; i++)
        {
            clock.UtcNow = clock.UtcNow.AddSeconds(1);
            var allowed = await assessment.EvaluateAsync(CreateRequest(Money.Of(100m)));
            Assert.True(allowed.Allowed);
        }

        clock.UtcNow = clock.UtcNow.AddSeconds(1);
        var sixth = await assessment.EvaluateAsync(CreateRequest(Money.Of(100m)));
        Assert.False(sixth.Allowed);
        Assert.Equal("account blocked", sixth.Reason);

        var duringBlock = await assessment.EvaluateAsync(CreateRequest(Money.Of(100m)));
        Assert.False(duringBlock.Allowed);
    }

    [Fact]
    public async Task VelocityWindow_61SecondsAfterFirstDoesNotBlock()
    {
        var clock = new MutableTimeProvider(
            new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero));
        var store = new InMemoryFraudActivityStore();
        store.SetAccount(AccountId, VerificationLevel.Basic);
        var assessment = new FraudAssessment(
            store,
            new PaymentLimitOptions(),
            new FraudRuntimeState(),
            clock);

        await assessment.EvaluateAsync(CreateRequest(Money.Of(100m)));
        for (var i = 0; i < 4; i++)
        {
            clock.UtcNow = clock.UtcNow.AddSeconds(10);
            await assessment.EvaluateAsync(CreateRequest(Money.Of(100m)));
        }

        clock.UtcNow = clock.UtcNow.AddSeconds(21);
        var sixth = await assessment.EvaluateAsync(CreateRequest(Money.Of(100m)));

        Assert.True(sixth.Allowed);
    }

    [Fact]
    public async Task LimitUpdate_AffectsSubsequentAssessments()
    {
        var (assessment, _, options) = CreateWithOptions(VerificationLevel.Basic);
        var limitStore = new PaymentLimitConfigurationStore(options);
        await limitStore.UpdateBasicDailyLimitAsync(4000m);

        var decision = await assessment.EvaluateAsync(CreateRequest(Money.Of(4000.01m)));

        Assert.False(decision.Allowed);
        Assert.Contains("4,000", decision.Reason);
    }

    private static (FraudAssessment Assessment, InMemoryFraudActivityStore Store) Create(
        VerificationLevel level)
    {
        var result = CreateWithOptions(level);
        return (result.Assessment, result.Store);
    }

    private static (
        FraudAssessment Assessment,
        InMemoryFraudActivityStore Store,
        PaymentLimitOptions Options) CreateWithOptions(
        VerificationLevel level)
    {
        var store = new InMemoryFraudActivityStore();
        store.SetAccount(AccountId, level);
        var options = new PaymentLimitOptions();
        var state = new FraudRuntimeState();
        var assessment = new FraudAssessment(
            store,
            options,
            state,
            new FixedTimeProvider(
                new DateTimeOffset(2026, 12, 17, 8, 0, 0, TimeSpan.Zero)));
        return (assessment, store, options);
    }

    private static FraudAssessmentRequest CreateRequest(Money amount) =>
        new(
            AccountId,
            null,
            Guid.NewGuid(),
            amount,
            DateTimeOffset.UtcNow);

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class MutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }
}