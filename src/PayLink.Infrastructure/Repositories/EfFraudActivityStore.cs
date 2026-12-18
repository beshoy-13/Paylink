using Microsoft.EntityFrameworkCore;

using PayLink.Accounts;
using PayLink.Fraud;
using PayLink.Infrastructure.Persistence;
using PayLink.Payments;

namespace PayLink.Infrastructure.Repositories;

public sealed class EfFraudActivityStore : IFraudActivityStore
{
    private readonly PayLinkDbContext _db;

    public EfFraudActivityStore(PayLinkDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        _db = db;
    }

    public async Task<FraudAccountSnapshot?> GetAccountAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        Account? account = await _db.Set<Account>()
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == accountId, cancellationToken);

        return account is null
            ? null
            : new FraudAccountSnapshot(
                account.Id,
                account.VerificationLevel,
                account.Status);
    }

    public async Task<IReadOnlyList<FraudPaymentActivity>> GetPaymentsSinceAsync(
        Guid accountId, DateTimeOffset since,
        CancellationToken cancellationToken = default)
    {
        var payments = await _db.Set<Payment>()
            .AsNoTracking()
            .Where(payment => payment.AccountId == accountId && payment.CreatedAt >= since)
            .ToListAsync(cancellationToken);

        return payments.Select(payment => new FraudPaymentActivity(
                payment.AccountId,
                payment.Amount,
                payment.Status,
                payment.CreatedAt))
            .ToList();
    }
}