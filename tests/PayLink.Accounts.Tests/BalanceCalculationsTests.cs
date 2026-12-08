using PayLink.Accounts;
using PayLink.SharedKernel;

namespace PayLink.Accounts.Tests;

public class BalanceCalculationsTests
{
    [Fact]
    public void Calculate_EmptyEntries_ReturnsZeroBalances()
    {
        var entries = Array.Empty<LedgerEntry>();

        var balances = BalanceCalculator.Calculate(entries);

        Assert.Equal(Money.Zero, balances.AvailableBalance);
        Assert.Equal(Money.Zero, balances.HeldBalance);
    }

    [Fact]
    public void TopUp_SingleTopUp_AvailableIncreaseByAmount()
    {
        var entries = new[] {new LedgerEntry(Money.Of(200.00m), LedgerEntryType.TopUp)};

        var balances = BalanceCalculator.Calculate(entries);

        Assert.Equal(Money.Of(200.00m), balances.AvailableBalance);
        Assert.Equal(Money.Zero, balances.HeldBalance);
    }

    [Fact]
    public void AgentCashDebit_AgentTopUpAmount_AvailableDecreasesByAmount()
    {
        var entries = new[]
        {
            new LedgerEntry(Money.Of(200.00m), LedgerEntryType.TopUp),
            new LedgerEntry(Money.Of(150.03m), LedgerEntryType.AgentCashDebit)
        };

        var balances = BalanceCalculator.Calculate(entries);

        Assert.Equal(Money.Of(49.97m), balances.AvailableBalance);
        Assert.Equal(Money.Zero, balances.HeldBalance);
    }


    [Fact]
    public void Hold_PaymentReachesFundsHeld_AvailableDecreasesHeldIncreasesSameAmount()
    {
        var entries = new[]
        {
            new LedgerEntry(Money.Of(500.00m), LedgerEntryType.TopUp),
            new LedgerEntry(Money.Of(180.00m), LedgerEntryType.Hold)
        };

        var balances = BalanceCalculator.Calculate(entries);

        Assert.Equal(Money.Of(320.00m), balances.AvailableBalance);
        Assert.Equal(Money.Of(180.00m), balances.HeldBalance);
    }

    [Fact]
    public void Release_PaymentFailed_AvailableIncreasesHeldDecreasesSameAmount()
    {
        var entries = new[]
        {
            new LedgerEntry(Money.Of(500.00m), LedgerEntryType.TopUp),
            new LedgerEntry(Money.Of(180.00m), LedgerEntryType.Hold),
            new LedgerEntry(Money.Of(180.00m), LedgerEntryType.Release)
        };

        var balances = BalanceCalculator.Calculate(entries);

        Assert.Equal(Money.Of(500.00m), balances.AvailableBalance);
        Assert.Equal(Money.Zero, balances.HeldBalance);
    }

    [Fact]
    public void FinalCharge_BillerConfirmed_AvailableUnchangedHeldDecreasesByAmount()
    {
        var entries = new[]
        {
            new LedgerEntry(Money.Of(500.00m), LedgerEntryType.TopUp),
            new LedgerEntry(Money.Of(352.50m), LedgerEntryType.Hold),
            new LedgerEntry(Money.Of(352.50m), LedgerEntryType.FinalCharge)
        };

        var balances = BalanceCalculator.Calculate(entries);

        Assert.Equal(Money.Of(147.50m), balances.AvailableBalance);
        Assert.Equal(Money.Zero, balances.HeldBalance);
    }

    [Fact]
    public void FeeIncome_PaymentCompleted_SystemAvailableIncreasesByAmount()
    {
        var entries = new[]
        {
            new LedgerEntry(Money.Of(2.50m), LedgerEntryType.FeeIncome)
        };

        var balances = BalanceCalculator.Calculate(entries);

        Assert.Equal(Money.Of(2.50m), balances.AvailableBalance);
        Assert.Equal(Money.Zero, balances.HeldBalance);
    }

    [Fact]
    public void Commission_PaymentCompletedAtAgent_AgentAvailableIncreasesByAmount()
    {
        var entries = new[]
        {
            new LedgerEntry(Money.Of(1.00m), LedgerEntryType.Commission)
        };

        var balances = BalanceCalculator.Calculate(entries);

        Assert.Equal(Money.Of(1.00m), balances.AvailableBalance);
        Assert.Equal(Money.Zero, balances.HeldBalance);
    }

    [Fact]
    public void Calculate_MultiplePaymentsInSequence_AccumulatesAvailableAndHeldCorrectly()
    {
        var entries = new[]
        {
            new LedgerEntry(Money.Of(1000.00m), LedgerEntryType.TopUp),
            new LedgerEntry(Money.Of(352.50m), LedgerEntryType.Hold),
            new LedgerEntry(Money.Of(352.50m), LedgerEntryType.FinalCharge),
            new LedgerEntry(Money.Of(200.00m), LedgerEntryType.Hold),
            new LedgerEntry(Money.Of(200.00m), LedgerEntryType.Release),
            new LedgerEntry(Money.Of(120.00m), LedgerEntryType.Hold)
        };

        var balances = BalanceCalculator.Calculate(entries);

        Assert.Equal(Money.Of(527.50m), balances.AvailableBalance);
        Assert.Equal(Money.Of(120.00m), balances.HeldBalance);
    }

    [Fact]
    public void Calculate_UnknownEntryType_Throws()
    {
        var entries = new[] { new LedgerEntry(Money.Of(10.00m), (LedgerEntryType)999) };

        Assert.Throws<ArgumentOutOfRangeException>(() => BalanceCalculator.Calculate(entries));
    }

    [Fact]
    public void Calculate_SameEntriesInDifferentOrder_GiveSameBalances()
    {
        var a = new LedgerEntry(Money.Of(1000.00m), LedgerEntryType.TopUp);
        var b = new LedgerEntry(Money.Of(352.50m), LedgerEntryType.Hold);

        var forward = BalanceCalculator.Calculate([a, b]);
        var backward = BalanceCalculator.Calculate([b, a]);

        Assert.Equal(forward, backward);
    }
}