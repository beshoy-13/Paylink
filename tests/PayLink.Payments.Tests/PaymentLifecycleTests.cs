using PayLink.Payments;
using PayLink.SharedKernel;

namespace PayLink.Payments.Tests;

public class PaymentLifecycleTests
{
    private static readonly (PaymentStatus From, PaymentStatus To)[] AllowedTransitionPairs =
    [
        (PaymentStatus.Initiated, PaymentStatus.FundsHeld),
        (PaymentStatus.Initiated, PaymentStatus.Rejected),
        (PaymentStatus.FundsHeld, PaymentStatus.SentToBiller),
        (PaymentStatus.SentToBiller, PaymentStatus.Completed),
        (PaymentStatus.SentToBiller, PaymentStatus.Failed),
        (PaymentStatus.SentToBiller, PaymentStatus.Unknown),
        (PaymentStatus.Unknown, PaymentStatus.Completed),
        (PaymentStatus.Unknown, PaymentStatus.Failed),
        (PaymentStatus.Failed, PaymentStatus.Refunded)
    ];

    public static TheoryData<PaymentStatus, PaymentStatus> AllowedTransitions
    {
        get
        {
            var data = new TheoryData<PaymentStatus, PaymentStatus>();
            foreach (var (from, to) in AllowedTransitionPairs)
            {
                data.Add(from, to);
            }

            return data;
        }
    }

    public static TheoryData<PaymentStatus, PaymentStatus> InvalidTransitions
    {
        get
        {
            var data = new TheoryData<PaymentStatus, PaymentStatus>();
            foreach (var from in Enum.GetValues<PaymentStatus>())
            {
                foreach (var to in Enum.GetValues<PaymentStatus>())
                {
                    if (!AllowedTransitionPairs.Contains((from, to)))
                    {
                        data.Add(from, to);
                    }
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(AllowedTransitions))]
    public void TransitionTo_AllowedTransition_UpdatesStatus(PaymentStatus from, PaymentStatus to)
    {
        var payment = CreatePaymentIn(from);

        payment.TransitionTo(to);

        Assert.Equal(to, payment.Status);
    }

    [Theory]
    [MemberData(nameof(InvalidTransitions))]
    public void TransitionTo_InvalidTransition_ThrowsAndPreservesStatus(
        PaymentStatus from,
        PaymentStatus to)
    {
        var payment = CreatePaymentIn(from);

        var exception = Assert.Throws<InvalidPaymentTransitionException>(() => payment.TransitionTo(to));

        Assert.Equal(from, exception.CurrentStatus);
        Assert.Equal(to, exception.AttemptedStatus);
        Assert.Equal(from, payment.Status);
    }

    [Fact]
    public void TransitionTo_DoesNotChangePaymentDetails()
    {
        var payment = CreatePayment();

        payment.TransitionTo(PaymentStatus.FundsHeld);
        payment.TransitionTo(PaymentStatus.SentToBiller);
        payment.TransitionTo(PaymentStatus.Completed);

        Assert.Equal(Money.Of(350m), payment.Amount);
        Assert.Equal(Money.Of(2.5m), payment.FeeAmount);
        Assert.Equal(Money.Of(352.5m), payment.TotalAmount);
        Assert.Equal("BILLER-REF-1", payment.BillerReference);
    }

    private static Payment CreatePaymentIn(PaymentStatus status)
    {
        var payment = CreatePayment();
        foreach (var nextStatus in PathTo(status))
        {
            payment.TransitionTo(nextStatus);
        }

        return payment;
    }

    private static PaymentStatus[] PathTo(PaymentStatus status) => status switch
    {
        PaymentStatus.Initiated => [],
        PaymentStatus.FundsHeld => [PaymentStatus.FundsHeld],
        PaymentStatus.SentToBiller => [PaymentStatus.FundsHeld, PaymentStatus.SentToBiller],
        PaymentStatus.Completed => [PaymentStatus.FundsHeld, PaymentStatus.SentToBiller, PaymentStatus.Completed],
        PaymentStatus.Rejected => [PaymentStatus.Rejected],
        PaymentStatus.Failed => [PaymentStatus.FundsHeld, PaymentStatus.SentToBiller, PaymentStatus.Failed],
        PaymentStatus.Unknown => [PaymentStatus.FundsHeld, PaymentStatus.SentToBiller, PaymentStatus.Unknown],
        PaymentStatus.Refunded =>
        [
            PaymentStatus.FundsHeld,
            PaymentStatus.SentToBiller,
            PaymentStatus.Failed,
            PaymentStatus.Refunded
        ],
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null)
    };

    private static Payment CreatePayment() => new(
        id: Guid.Parse("a16a8017-527a-4a63-b51a-23cb16998e54"),
        accountId: Guid.Parse("c9188493-1a66-4f34-8838-57bb3d94b442"),
        agentAccountId: null,
        billerServiceId: Guid.Parse("15ce91fc-710a-46a1-a1ec-c72c33852fb1"),
        amount: Money.Of(350m),
        feeAmount: Money.Of(2.5m),
        totalAmount: Money.Of(352.5m),
        createdAt: new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero),
        billerReference: "BILLER-REF-1");
}