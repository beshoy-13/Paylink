namespace PayLink.Payments;

internal abstract class PaymentState
{
    public abstract PaymentStatus Status { get; }
    public abstract PaymentState TransitionTo(PaymentStatus nextStatus);

    // Rebuilds the state object when a payment is loaded from the database.
    public static PaymentState FromStatus(PaymentStatus status) => status switch
    {
        PaymentStatus.Initiated => InitiatedPaymentState.Instance,
        PaymentStatus.FundsHeld => FundsHeldPaymentState.Instance,
        PaymentStatus.SentToBiller => SentToBillerPaymentState.Instance,
        PaymentStatus.Completed => CompletedPaymentState.Instance,
        PaymentStatus.Rejected => RejectedPaymentState.Instance,
        PaymentStatus.Failed => FailedPaymentState.Instance,
        PaymentStatus.Unknown => UnknownPaymentState.Instance,
        PaymentStatus.Refunded => RefundedPaymentState.Instance,
        _ => throw new ArgumentOutOfRangeException(
            nameof(status), status, "Unknown payment status.")
    };

    protected InvalidPaymentTransitionException InvalidTransition(PaymentStatus nextStatus) =>
        new(Status, nextStatus);
}

internal sealed class InitiatedPaymentState : PaymentState
{
    public static InitiatedPaymentState Instance { get; } = new();

    private InitiatedPaymentState()
    {
    }

    public override PaymentStatus Status => PaymentStatus.Initiated;

    public override PaymentState TransitionTo(PaymentStatus nextStatus) => nextStatus switch
    {
        PaymentStatus.FundsHeld => FundsHeldPaymentState.Instance,
        PaymentStatus.Rejected => RejectedPaymentState.Instance,
        _ => throw InvalidTransition(nextStatus)
    };
}

internal sealed class FundsHeldPaymentState : PaymentState
{
    public static FundsHeldPaymentState Instance { get; } = new();

    private FundsHeldPaymentState()
    {
    }

    public override PaymentStatus Status => PaymentStatus.FundsHeld;

    public override PaymentState TransitionTo(PaymentStatus nextStatus) => nextStatus switch
    {
        PaymentStatus.SentToBiller => SentToBillerPaymentState.Instance,
        _ => throw InvalidTransition(nextStatus)
    };
}

internal sealed class SentToBillerPaymentState : PaymentState
{
    public static SentToBillerPaymentState Instance { get; } = new();

    private SentToBillerPaymentState()
    {
    }

    public override PaymentStatus Status => PaymentStatus.SentToBiller;

    public override PaymentState TransitionTo(PaymentStatus nextStatus) => nextStatus switch
    {
        PaymentStatus.Completed => CompletedPaymentState.Instance,
        PaymentStatus.Failed => FailedPaymentState.Instance,
        PaymentStatus.Unknown => UnknownPaymentState.Instance,
        _ => throw InvalidTransition(nextStatus)
    };
}

internal sealed class UnknownPaymentState : PaymentState
{
    public static UnknownPaymentState Instance { get; } = new();

    private UnknownPaymentState()
    {
    }

    public override PaymentStatus Status => PaymentStatus.Unknown;

    public override PaymentState TransitionTo(PaymentStatus nextStatus) => nextStatus switch
    {
        PaymentStatus.Completed => CompletedPaymentState.Instance,
        PaymentStatus.Failed => FailedPaymentState.Instance,
        _ => throw InvalidTransition(nextStatus)
    };
}

internal abstract class FinalPaymentState : PaymentState
{
    public sealed override PaymentState TransitionTo(PaymentStatus nextStatus) =>
        throw InvalidTransition(nextStatus);
}

internal sealed class CompletedPaymentState : FinalPaymentState
{
    public static CompletedPaymentState Instance { get; } = new();

    private CompletedPaymentState()
    {
    }

    public override PaymentStatus Status => PaymentStatus.Completed;
}

internal sealed class RejectedPaymentState : FinalPaymentState
{
    public static RejectedPaymentState Instance { get; } = new();

    private RejectedPaymentState()
    {
    }

    public override PaymentStatus Status => PaymentStatus.Rejected;
}

internal sealed class FailedPaymentState : PaymentState
{
    public static FailedPaymentState Instance { get; } = new();

    private FailedPaymentState()
    {
    }

    public override PaymentStatus Status => PaymentStatus.Failed;

    public override PaymentState TransitionTo(PaymentStatus nextStatus) => nextStatus switch
    {
        PaymentStatus.Refunded => RefundedPaymentState.Instance,
        _ => throw InvalidTransition(nextStatus)
    };
}

internal sealed class RefundedPaymentState : FinalPaymentState
{
    public static RefundedPaymentState Instance { get; } = new();

    private RefundedPaymentState()
    {
    }

    public override PaymentStatus Status => PaymentStatus.Refunded;
}