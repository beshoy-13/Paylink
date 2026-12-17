using Microsoft.EntityFrameworkCore;

using PayLink.Accounts;
using PayLink.Infrastructure.Persistence;
using PayLink.SharedKernel;

namespace PayLink.Infrastructure.Repositories;

internal sealed class WalletRepository : IWalletRepository
{
    private readonly PayLinkDbContext _db;

    public WalletRepository(PayLinkDbContext db)
    {
        _db = db;
    }

    public async Task<bool> WalletExistsAsync(Guid walletId)
        => await _db.Set<Wallet>()
                    .AnyAsync(w => w.Id == walletId);

    public async Task<IReadOnlyList<LedgerEntry>> GetEntriesAsync(Guid walletId)
        => await _db.Set<LedgerEntry>()
                    .AsNoTracking()
                    .Where(e => e.WalletId == walletId)
                    .ToListAsync();

    public async Task<Guid?> FindWalletIdByAccountAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
        => await _db.Set<Wallet>()
                    .Where(w => w.AccountId == accountId)
                    .Select(w => (Guid?)w.Id)
                    .FirstOrDefaultAsync(cancellationToken);

    public async Task<WalletResult> PlaceHoldAsync(
        Guid walletId,
        Guid paymentId,
        Money total,
        CancellationToken cancellationToken = default)
    {
        if (total <= Money.Zero)
            return WalletResult.Failed(WalletFailure.InvalidAmount);
        if (!await WalletExistsAsync(walletId))
            return WalletResult.Failed(WalletFailure.WalletNotFound);

        LedgerEntry[] existing = await _db.Set<LedgerEntry>()
            .Where(e => e.PaymentId == paymentId)
            .ToArrayAsync(cancellationToken);

        if (existing.Any(e => e.EntryType == LedgerEntryType.Hold))
            return WalletResult.Success();
        if (existing.Any(e => e.EntryType is LedgerEntryType.FinalCharge or LedgerEntryType.Release))
            return existing.Any(e => e.EntryType == LedgerEntryType.FinalCharge)
                ? WalletResult.Failed(WalletFailure.HoldAlreadyCompleted)
                : WalletResult.Failed(WalletFailure.HoldAlreadyReleased);

        IReadOnlyList<LedgerEntry> entries =
            await GetEntriesAsync(walletId);
        WalletBalances balances = BalanceCalculator.Calculate(entries);
        if (balances.AvailableBalance < total)
            return WalletResult.Failed(WalletFailure.InsufficientFunds);

        _db.Add(new LedgerEntry(
            walletId,
            total,
            LedgerEntryType.Hold,
            DateTimeOffset.UtcNow,
            paymentId: paymentId,
            description: $"Hold of {total.Amount:0.00}"));

        await _db.SaveChangesAsync(cancellationToken);
        return WalletResult.Success();
    }

    public async Task<WalletResult> ReleaseHoldAsync(
        Guid paymentId,
        CancellationToken cancellationToken = default)
    {
        LedgerEntry[] entries = await _db.Set<LedgerEntry>()
            .Where(e => e.PaymentId == paymentId)
            .ToArrayAsync(cancellationToken);

        LedgerEntry? hold = entries.FirstOrDefault(e => e.EntryType == LedgerEntryType.Hold);
        if (hold is null)
            return WalletResult.Failed(WalletFailure.HoldNotFound);
        if (entries.Any(e => e.EntryType == LedgerEntryType.Release))
            return WalletResult.Success();
        if (entries.Any(e => e.EntryType == LedgerEntryType.FinalCharge))
            return WalletResult.Failed(WalletFailure.HoldAlreadyCompleted);

        _db.Add(new LedgerEntry(
            hold.WalletId,
            hold.Amount,
            LedgerEntryType.Release,
            DateTimeOffset.UtcNow,
            paymentId: paymentId,
            description: $"Release of {hold.Amount.Amount:0.00}"));

        await _db.SaveChangesAsync(cancellationToken);
        return WalletResult.Success();
    }

    public async Task<WalletResult> CompleteHoldAsync(
        Guid paymentId,
        Money billAmount,
        Money fee,
        Money commission,
        Guid? agentAccountId,
        CancellationToken cancellationToken = default)
    {
        if (billAmount <= Money.Zero)
            return WalletResult.Failed(WalletFailure.InvalidAmount);
        if (fee < Money.Zero || commission < Money.Zero)
            return WalletResult.Failed(WalletFailure.InvalidAmount);

        LedgerEntry[] entries = await _db.Set<LedgerEntry>()
            .Where(e => e.PaymentId == paymentId)
            .ToArrayAsync(cancellationToken);

        LedgerEntry? hold = entries.FirstOrDefault(e => e.EntryType == LedgerEntryType.Hold);
        if (hold is null)
            return WalletResult.Failed(WalletFailure.HoldNotFound);
        if (entries.Any(e => e.EntryType == LedgerEntryType.FinalCharge))
            return WalletResult.Success();
        if (entries.Any(e => e.EntryType == LedgerEntryType.Release))
            return WalletResult.Failed(WalletFailure.HoldAlreadyReleased);
        if (hold.Amount != billAmount + fee)
            return WalletResult.Failed(WalletFailure.AmountMismatch);

        _db.Add(new LedgerEntry(
            hold.WalletId,
            hold.Amount,
            LedgerEntryType.FinalCharge,
            DateTimeOffset.UtcNow,
            paymentId: paymentId,
            description: $"Final charge of {hold.Amount.Amount:0.00}"));

        if (fee > Money.Zero)
        {
            _db.Add(new LedgerEntry(
                hold.WalletId,
                fee,
                LedgerEntryType.FeeIncome,
                DateTimeOffset.UtcNow,
                paymentId: paymentId,
                description: $"Fee income of {fee.Amount:0.00}"));
        }

        if (agentAccountId is { } agentId && commission > Money.Zero)
        {
            Guid? agentWalletId =
                await FindWalletIdByAccountAsync(agentId, cancellationToken);
            if (agentWalletId is null)
                return WalletResult.Failed(WalletFailure.AgentNotFound);

            _db.Add(new LedgerEntry(
                agentWalletId.Value,
                commission,
                LedgerEntryType.Commission,
                DateTimeOffset.UtcNow,
                paymentId: paymentId,
                description: $"Commission of {commission.Amount:0.00}"));
        }

        await _db.SaveChangesAsync(cancellationToken);
        return WalletResult.Success();
    }

    public async Task<WalletResult> TopUpAsync(
        Guid topUpId,
        Guid walletId,
        Money amount,
        TopUpMethod method,
        Guid? agentAccountId,
        string? reference,
        CancellationToken cancellationToken = default)
    {
        if (amount <= Money.Zero)
            return WalletResult.Failed(WalletFailure.InvalidAmount);
        if (!await WalletExistsAsync(walletId))
            return WalletResult.Failed(WalletFailure.WalletNotFound);

        bool alreadyPosted = await _db.Set<LedgerEntry>()
            .AnyAsync(e => e.TopUpId == topUpId, cancellationToken);
        if (alreadyPosted)
            return WalletResult.Success();

        LedgerEntry topUp = new(
            walletId,
            amount,
            LedgerEntryType.TopUp,
            DateTimeOffset.UtcNow,
            topUpId: topUpId,
            description: reference);
        _db.Add(topUp);

        if (method == TopUpMethod.AgentCash)
        {
            if (agentAccountId is not { } agentId)
                return WalletResult.Failed(WalletFailure.AgentNotFound);

            Guid? agentWalletId =
                await FindWalletIdByAccountAsync(agentId, cancellationToken);
            if (agentWalletId is null)
                return WalletResult.Failed(WalletFailure.AgentNotFound);

            IReadOnlyList<LedgerEntry> agentEntries =
                await GetEntriesAsync(agentWalletId.Value);
            WalletBalances agentBalances =
                BalanceCalculator.Calculate(agentEntries);
            if (agentBalances.AvailableBalance < amount)
                return WalletResult.Failed(WalletFailure.AgentInsufficientFunds);

            _db.Add(new LedgerEntry(
                agentWalletId.Value,
                amount,
                LedgerEntryType.AgentCashDebit,
                DateTimeOffset.UtcNow,
                topUpId: topUpId,
                description: $"Cash top-up for wallet {walletId}"));
        }

        await _db.SaveChangesAsync(cancellationToken);
        return WalletResult.Success();
    }
}