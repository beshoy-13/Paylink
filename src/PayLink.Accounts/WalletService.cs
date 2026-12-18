using System.Text.Json;

using PayLink.SharedKernel;
using PayLink.SharedKernel.Auditing;

namespace PayLink.Accounts;

internal sealed class WalletService : IWalletOperations
{
    private readonly IWalletRepository _repository;
    private readonly ICardGateway _cardGateway;
    private readonly IAuditLogger _audit;

    public WalletService(IWalletRepository repository, IAuditLogger audit, ICardGateway? cardGateway = null)
    {
        _repository = repository;
        _cardGateway = cardGateway ?? new SimulatedCardGateway();
        _audit = audit;

    }

    public async Task<WalletBalances?> GetBalancesAsync(Guid walletId)
    {
        if (!await _repository.WalletExistsAsync(walletId))
        {
            return null;
        }
        var entries = await _repository.GetEntriesAsync(walletId);
        var balances = BalanceCalculator.Calculate(entries);
        return balances;

    }
    public async Task<WalletResult> PlaceHoldAsync(Guid walletId, Guid paymentId, Money total)
    {
        if (total <= Money.Zero)
            return WalletResult.Failed(WalletFailure.InvalidAmount);

        for (var attempt = 0; attempt < 3; attempt++)
        {
            var existing = await _repository.GetHoldByPaymentIdAsync(paymentId);
            // handles repeated requests
            if (existing is not null)
            {
                if (existing.WalletId != walletId || existing.Amount != total)
                    return WalletResult.Failed(WalletFailure.HoldMismatch);

                return existing.Status switch
                {
                    HoldStatus.Held => WalletResult.Success(),
                    HoldStatus.Released => WalletResult.Failed(WalletFailure.HoldAlreadyReleased),
                    _ => WalletResult.Failed(WalletFailure.HoldAlreadyCompleted),
                };
            }


            var wallet = await _repository.GetWalletAsync(walletId);
            if (wallet is null)
                return WalletResult.Failed(WalletFailure.WalletNotFound);

            var balances = await GetBalancesAsync(walletId);
            if (balances is null)
                return WalletResult.Failed(WalletFailure.WalletNotFound);
            if (balances.AvailableBalance < total)
                return WalletResult.Failed(WalletFailure.InsufficientFunds);

            var now = DateTimeOffset.UtcNow;
            wallet.Touch();  // for hard case 4 (increment version)
            _repository.AddHold(new Hold(walletId, paymentId, total, now));
            _repository.AddEntry(new LedgerEntry(walletId, total, LedgerEntryType.Hold, now,
                                                paymentId: paymentId));

            Audit(wallet.AccountId, "HoldPlaced", "Payment", paymentId, now);

            if (await _repository.TrySaveAsync())
                return WalletResult.Success();
        }

        return WalletResult.Failed(WalletFailure.ConcurrentUpdate);

    }

    public async Task<WalletResult> ReleaseHoldAsync(Guid paymentId)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var hold = await _repository.GetHoldByPaymentIdAsync(paymentId);
            if (hold is null)
                return WalletResult.Failed(WalletFailure.HoldNotFound);
            if (hold.Status == HoldStatus.Released)
                return WalletResult.Success();
            if (hold.Status == HoldStatus.Completed)
                return WalletResult.Failed(WalletFailure.HoldAlreadyCompleted);

            var wallet = await _repository.GetWalletAsync(hold.WalletId);
            if (wallet is null)
                return WalletResult.Failed(WalletFailure.WalletNotFound);

            var now = DateTimeOffset.UtcNow;
            wallet.Touch();
            hold.MarkReleased(now);
            _repository.AddEntry(new LedgerEntry(hold.WalletId, hold.Amount,
                LedgerEntryType.Release, now, paymentId: paymentId));

            Audit(wallet.AccountId, "HoldReleased", "Payment", paymentId, now);

            if (await _repository.TrySaveAsync())
                return WalletResult.Success();
        }

        return WalletResult.Failed(WalletFailure.ConcurrentUpdate);
    }

    public async Task<WalletResult> CompleteHoldAsync(
        Guid paymentId, Money billAmount, Money fee, Money commission, Guid? agentId)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var hold = await _repository.GetHoldByPaymentIdAsync(paymentId);
            if (hold is null)
                return WalletResult.Failed(WalletFailure.HoldNotFound);
            if (hold.Status == HoldStatus.Completed)
                return WalletResult.Success();                                // a repeat
            if (hold.Status == HoldStatus.Released)
                return WalletResult.Failed(WalletFailure.HoldAlreadyReleased);

            if (billAmount + fee != hold.Amount || commission > fee
                || (commission > Money.Zero && agentId is null))
                return WalletResult.Failed(WalletFailure.InvalidAmount);

            // Look everything up before changing anything.
            var feeIncome = fee - commission;
            Guid? systemWalletId = null;
            Guid? agentWalletId = null;
            if (feeIncome > Money.Zero)
                systemWalletId = await _repository.GetSystemWalletIdAsync();
            if (commission > Money.Zero)
                agentWalletId = await _repository.GetWalletIdByAccountIdAsync(agentId!.Value);

            if ((feeIncome > Money.Zero && systemWalletId is null)
                || (commission > Money.Zero && agentWalletId is null))
                return WalletResult.Failed(WalletFailure.WalletNotFound);

            var wallet = await _repository.GetWalletAsync(hold.WalletId);
            if (wallet is null)
                return WalletResult.Failed(WalletFailure.WalletNotFound);

            var now = DateTimeOffset.UtcNow;
            wallet.Touch();
            hold.MarkCompleted(now);
            _repository.AddEntry(new LedgerEntry(hold.WalletId, hold.Amount, LedgerEntryType.FinalCharge,
                                                now, paymentId: paymentId));
            if (feeIncome > Money.Zero)
                _repository.AddEntry(new LedgerEntry(systemWalletId!.Value, feeIncome,
                                                    LedgerEntryType.FeeIncome, now, paymentId: paymentId));
            if (commission > Money.Zero)
                _repository.AddEntry(new LedgerEntry(agentWalletId!.Value, commission,
                                                    LedgerEntryType.Commission, now, paymentId: paymentId));

            Audit(wallet.AccountId, "HoldCompleted", "Payment", paymentId, now);

            if (await _repository.TrySaveAsync())
                return WalletResult.Success();
        }

        return WalletResult.Failed(WalletFailure.ConcurrentUpdate);
    }

    public async Task<WalletResult> TopUpAsync(
        Guid topUpId, Guid walletId, Money amount, TopUpMethod method,
        Guid? agentId, string? reference)
    {
        if (amount <= Money.Zero)
            return WalletResult.Failed(WalletFailure.InvalidAmount);

        var isAgentCash = method == TopUpMethod.AgentCash;
        if (isAgentCash && agentId is null)
            return WalletResult.Failed(WalletFailure.NotAnAgent);

        bool? cardApproved = null;   // so a retry of the loop never charges the card twice

        for (var attempt = 0; attempt < 3; attempt++)
        {
            var wallet = await _repository.GetWalletAsync(walletId);
            var owner = await _repository.GetWalletOwnerAsync(walletId);
            if (wallet is null || owner is null)
                return WalletResult.Failed(WalletFailure.WalletNotFound);

            var initiatorId = isAgentCash ? agentId!.Value : owner.AccountId;

            var existing = await _repository.GetTopUpAsync(topUpId);
            if (existing is not null)
            {
                if (existing.WalletId != walletId || existing.Amount != amount
                    || existing.Method != method || existing.InitiatedByAccountId != initiatorId
                    || existing.ExternalReference != reference)
                    return WalletResult.Failed(WalletFailure.TopUpMismatch);

                if (existing.Status == TopUpStatus.Completed)
                    return WalletResult.Success();

                return WalletResult.Failed(isAgentCash
                    ? WalletFailure.InsufficientFunds
                    : WalletFailure.CardDeclined);
            }

            if (owner.IsBlocked)
                return WalletResult.Failed(WalletFailure.AccountBlocked);

            Wallet? agentWallet = null;
            WalletFailure? failure = null;

            if (isAgentCash)
            {
                var agentWalletId = await _repository.GetWalletIdByAccountIdAsync(initiatorId);
                if (agentWalletId is null)
                    return WalletResult.Failed(WalletFailure.WalletNotFound);

                agentWallet = await _repository.GetWalletAsync(agentWalletId.Value);
                var agent = await _repository.GetWalletOwnerAsync(agentWalletId.Value);
                if (agentWallet is null || agent is null)
                    return WalletResult.Failed(WalletFailure.WalletNotFound);
                if (!agent.IsAgent || agentWalletId.Value == walletId)
                    return WalletResult.Failed(WalletFailure.NotAnAgent);
                if (agent.IsBlocked)
                    return WalletResult.Failed(WalletFailure.AccountBlocked);

                var balances = await GetBalancesAsync(agentWalletId.Value);
                if (balances is null || balances.AvailableBalance < amount)
                    failure = WalletFailure.InsufficientFunds;
            }
            else
            {
                cardApproved ??= await _cardGateway.ChargeAsync(topUpId, reference ?? "", amount);
                if (cardApproved == false)
                    failure = WalletFailure.CardDeclined;
            }

            var now = DateTimeOffset.UtcNow;
            _repository.AddTopUp(new TopUp(topUpId, walletId, initiatorId, amount, method,
                failure is null ? TopUpStatus.Completed : TopUpStatus.Failed, reference, now));

            if (failure is null)
            {
                _repository.AddEntry(new LedgerEntry(walletId, amount,
                    LedgerEntryType.TopUp, now, topUpId: topUpId));

                if (agentWallet is not null)
                {
                    agentWallet.Touch();   // stops two top-ups overdrawing the agent
                    _repository.AddEntry(new LedgerEntry(agentWallet.Id, amount,
                        LedgerEntryType.AgentCashDebit, now, topUpId: topUpId));
                }
            }

            var details = failure is null ? null : JsonSerializer.Serialize(new { reason = failure.ToString() });
            Audit(initiatorId, failure is null ? "TopUpCompleted" : "TopUpFailed", "TopUp", topUpId, now, details);

            if (await _repository.TrySaveAsync())
                return failure is null
                    ? WalletResult.Success()
                    : WalletResult.Failed(failure.Value);
        }

        return WalletResult.Failed(WalletFailure.ConcurrentUpdate);
    }

    // helper
    private void Audit(Guid? actor, string eventType, string entityType, Guid entityId, DateTimeOffset now, string? details = null)
    => _audit.Record(new AuditEvent(Guid.NewGuid(), actor, eventType, entityType, entityId, details, now));
}