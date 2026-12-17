using PayLink.SharedKernel;

namespace PayLink.Accounts;

internal sealed class WalletService : IWalletOperations
{
    private readonly IWalletRepository _repository;

    public WalletService(IWalletRepository repository)
    {
        _repository = repository;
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
                if(existing.WalletId != walletId || existing.Amount != total) 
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

            if (await _repository.TrySaveAsync())
                return WalletResult.Success();
        }

        return WalletResult.Failed(WalletFailure.ConcurrentUpdate);
    }

    public Task<WalletResult> TopUpAsync(
        Guid topUpId, Guid walletId, Money amount, TopUpMethod method,
        Guid? agentId, string? reference)
        => throw new NotImplementedException();
}