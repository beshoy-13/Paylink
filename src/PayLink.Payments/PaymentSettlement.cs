using PayLink.Accounts;
using PayLink.Fees;
using PayLink.SharedKernel;

namespace PayLink.Payments;

/// <summary>
/// The wallet settlement inputs for one payment. The same value is produced
/// for normal orchestration and Unknown-payment recovery.
/// </summary>
public sealed record PaymentSettlement(
    Money BillAmount,
    Money Fee,
    Money Commission,
    Money Total,
    Guid? AgentAccountId);

/// <summary>
/// Shared settlement seam for payment completion. Both the normal payment
/// orchestrator and Unknown-payment recovery call this class so they always
/// pass the same amounts to the wallet.
/// The commission comes from the existing <see cref="IFeeCalculation"/>
/// contract. When no agent is attached to the payment, no commission is
/// credited. If the commission owner changes the calculation implementation,
/// both payment flows use the new result automatically.
/// </summary>
public sealed class PaymentSettlementService
{
    private readonly IFeeCalculation _feeCalculation;
    private readonly IWalletOperations _walletOperations;

    public PaymentSettlementService(
        IFeeCalculation feeCalculation,
        IWalletOperations walletOperations)
    {
        ArgumentNullException.ThrowIfNull(feeCalculation);
        ArgumentNullException.ThrowIfNull(walletOperations);

        _feeCalculation = feeCalculation;
        _walletOperations = walletOperations;
    }

    /// <summary>Calculates the bill, fee, commission and total settlement inputs.</summary>
    public PaymentSettlement Calculate(Payment payment)
    {
        ArgumentNullException.ThrowIfNull(payment);

        Money commission = payment.AgentAccountId is null
            ? Money.Zero
            : _feeCalculation.CalculateAgentCommission(payment.FeeAmount);

        return new PaymentSettlement(
            payment.Amount,
            payment.FeeAmount,
            commission,
            payment.TotalAmount,
            payment.AgentAccountId);
    }

    /// <summary>Completes the payment hold using the shared settlement calculation.</summary>
    public Task<WalletResult> CompleteHoldAsync(Payment payment)
    {
        PaymentSettlement settlement = Calculate(payment);
        return _walletOperations.CompleteHoldAsync(
            payment.Id,
            settlement.BillAmount,
            settlement.Fee,
            settlement.Commission,
            settlement.AgentAccountId);
    }
}