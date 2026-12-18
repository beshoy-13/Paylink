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

    [Fact]
    public async Task SixPaymentsInTheSameSecond_AreBlocked()
    {
        var (assessment, _) = Create(VerificationLevel.Basic); // clock is frozen

        for (var i = 0; i < 5; i++)
            Assert.True((await assessment.EvaluateAsync(CreateRequest(Money.Of(100m)))).Allowed);

        var sixth = await assessment.EvaluateAsync(CreateRequest(Money.Of(100m)));
        Assert.False(sixth.Allowed);
    }

    [Fact]
    public void RegisterAttempt_FifthIsNotBlocked_SixthIsBlocked()
    {
        var state = new FraudRuntimeState();
        var window = TimeSpan.FromSeconds(60);
        var blockFor = TimeSpan.FromMinutes(10);

        for (var i = 0; i < 5; i++)
            Assert.False(state.RegisterAttempt(AccountId, T0, window, 5, blockFor));

        Assert.True(state.RegisterAttempt(AccountId, T0, window, 5, blockFor));
        Assert.True(state.IsBlocked(AccountId, T0));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(10)]
    public void RegisterAttempt_RespectsConfiguredMaximum(int max)
    {
        var state = new FraudRuntimeState();
        var window = TimeSpan.FromSeconds(60);
        var blockFor = TimeSpan.FromMinutes(10);

        for (var i = 0; i < max; i++)
            Assert.False(state.RegisterAttempt(AccountId, T0, window, max, blockFor));

        Assert.True(state.RegisterAttempt(AccountId, T0, window, max, blockFor));
    }

    [Theory]
    [InlineData(59, false)]
    [InlineData(60, true)]
    public async Task SixthPayment_WindowBoundary(int secondsLater, bool allowed)
    {
        var (assessment, _, clock) = CreateWithClock(T0);

        for (var i = 0; i < 5; i++)
            Assert.True(await Pay(assessment));

        clock.UtcNow = T0.AddSeconds(secondsLater);

        Assert.Equal(allowed, await Pay(assessment));
    }

    [Theory]
    [InlineData(599, false)]  // 9:59 after the block started
    [InlineData(600, true)]   // exactly 10:00, the block has ended
    public async Task VelocityBlock_DurationBoundary(int secondsAfterBlock, bool allowed)
    {
        var (assessment, _, clock) = CreateWithClock(T0);

        for (var i = 0; i < 6; i++)   // the 6th starts the block at T0
            await Pay(assessment);

        clock.UtcNow = T0.AddSeconds(secondsAfterBlock);

        Assert.Equal(allowed, await Pay(assessment));
    }

    [Fact]
    public async Task AttemptsDuringBlock_DoNotExtendIt()
    {
        var (assessment, _, clock) = CreateWithClock(T0);

        for (var i = 0; i < 6; i++)
            await Pay(assessment);

        clock.UtcNow = T0.AddMinutes(5);
        Assert.False(await Pay(assessment));      // denied while blocked

        clock.UtcNow = T0.AddMinutes(10);
        Assert.True(await Pay(assessment));       // still ends at the original time
    }

    [Fact]
    public async Task AfterBlockExpires_AccountGetsAFreshBudgetOfFive()
    {
        var (assessment, _, clock) = CreateWithClock(T0);

        for (var i = 0; i < 6; i++)
            await Pay(assessment);

        clock.UtcNow = T0.AddMinutes(10).AddSeconds(1);

        for (var i = 0; i < 5; i++)
            Assert.True(await Pay(assessment));

        Assert.False(await Pay(assessment));      // blocked again on the 6th
    }

    [Fact]
    public async Task BlockingOneAccount_DoesNotAffectAnother()
    {
        var (assessment, store, _) = CreateWithClock(T0);
        var otherId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        store.SetAccount(otherId, VerificationLevel.Basic);

        for (var i = 0; i < 6; i++)
            await Pay(assessment);                // AccountId is now blocked

        var other = await assessment.EvaluateAsync(new FraudAssessmentRequest(
            otherId, null, Guid.NewGuid(), Money.Of(100m), DateTimeOffset.UtcNow));

        Assert.True(other.Allowed);
    }

    [Fact]
    public async Task PaymentsRejectedForAmount_DoNotCountTowardVelocity()
    {
        var (assessment, _, _) = CreateWithClock(T0);

        for (var i = 0; i < 10; i++)
        {
            var tooSmall = await assessment.EvaluateAsync(CreateRequest(Money.Of(4.99m)));
            Assert.False(tooSmall.Allowed);
        }

        for (var i = 0; i < 5; i++)
            Assert.True(await Pay(assessment));
    }


    [Theory]
    [InlineData("2026-12-16T21:30:00+00:00", true)]   // 23:30 Cairo, yesterday: ignored
    [InlineData("2026-12-16T22:30:00+00:00", false)]  // 00:30 Cairo, today: counted
    public async Task DailyLimit_UsesCairoMidnight(string paymentTime, bool allowed)
    {
        var (assessment, store, _) = CreateWithClock(
            new DateTimeOffset(2026, 12, 17, 8, 0, 0, TimeSpan.Zero));

        store.RecordPayment(new FraudPaymentActivity(
            AccountId,
            Money.Of(4800m),
            PaymentStatus.Completed,
            DateTimeOffset.Parse(paymentTime)));

        var decision = await assessment.EvaluateAsync(CreateRequest(Money.Of(300m)));

        Assert.Equal(allowed, decision.Allowed);
    }

    [Theory]
    [InlineData(PaymentStatus.Completed, false)]
    [InlineData(PaymentStatus.FundsHeld, false)]
    [InlineData(PaymentStatus.SentToBiller, false)]
    [InlineData(PaymentStatus.Unknown, false)]
    [InlineData(PaymentStatus.Failed, true)]
    [InlineData(PaymentStatus.Rejected, true)]
    [InlineData(PaymentStatus.Refunded, true)]
    [InlineData(PaymentStatus.Initiated, true)]
    public async Task DailyLimit_OnlyCountsMoneyThatIsStillCommitted(
        PaymentStatus status, bool allowed)
    {
        var (assessment, store, _) = CreateWithClock(T0);

        store.RecordPayment(new FraudPaymentActivity(
            AccountId, Money.Of(4800m), status, T0.AddMinutes(-30)));

        var decision = await assessment.EvaluateAsync(CreateRequest(Money.Of(300m)));

        Assert.Equal(allowed, decision.Allowed);
    }

    [Fact]
    public async Task Velocity_CountsPersistedPayments_AfterRestart()
    {
        var (assessment, store, _) = CreateWithClock(T0);   // fresh FraudRuntimeState = "restarted"
        for (var i = 0; i < 5; i++)
            store.RecordPayment(new FraudPaymentActivity(
                AccountId, Money.Of(100m), PaymentStatus.Failed, T0.AddSeconds(-10 - i)));

        Assert.False(await Pay(assessment));    // this is the 6th in the window
    }

    [Fact]
    public async Task Velocity_IgnoresPersistedPaymentsOlderThanWindow()
    {
        var (assessment, store, _) = CreateWithClock(T0);
        for (var i = 0; i < 5; i++)
            store.RecordPayment(new FraudPaymentActivity(
                AccountId, Money.Of(100m), PaymentStatus.Failed, T0.AddSeconds(-61 - i)));

        Assert.True(await Pay(assessment));
    }

    [Fact]
    public async Task Velocity_PersistedPaymentsAreCountedOnlyOnce()
    {
        var (assessment, store, _) = CreateWithClock(T0);
        for (var i = 0; i < 2; i++)
            store.RecordPayment(new FraudPaymentActivity(
                AccountId, Money.Of(100m), PaymentStatus.Completed, T0.AddSeconds(-5 - i)));

        for (var i = 0; i < 3; i++)
            Assert.True(await Pay(assessment));

        Assert.False(await Pay(assessment));
    }


    /*  --- Helpers ---  */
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

    private static readonly DateTimeOffset T0 =
    new(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);

    private static (FraudAssessment Assessment,
                    InMemoryFraudActivityStore Store,
                    MutableTimeProvider Clock) CreateWithClock(
        DateTimeOffset start,
        VerificationLevel level = VerificationLevel.Basic)
    {
        var clock = new MutableTimeProvider(start);
        var store = new InMemoryFraudActivityStore();
        store.SetAccount(AccountId, level);
        var assessment = new FraudAssessment(
            store, new PaymentLimitOptions(), new FraudRuntimeState(), clock);
        return (assessment, store, clock);
    }

    private static async Task<bool> Pay(FraudAssessment assessment) =>
        (await assessment.EvaluateAsync(CreateRequest(Money.Of(100m)))).Allowed;
}