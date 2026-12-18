using System.Collections.Concurrent;

using PayLink.Accounts;
using PayLink.Payments;

namespace PayLink.Fraud;

public sealed class InMemoryFraudActivityStore : IFraudActivityStore
{
    private readonly ConcurrentDictionary<Guid, FraudAccountSnapshot> _accounts = new();
    private readonly ConcurrentDictionary<Guid, ConcurrentQueue<FraudPaymentActivity>> _payments = new();

    public void SetAccount(FraudAccountSnapshot account) =>
        _accounts[account.AccountId] = account;

    public void SetAccount(
        Guid accountId,
        VerificationLevel verificationLevel,
        AccountStatus status = AccountStatus.Active) =>
        SetAccount(new FraudAccountSnapshot(accountId, verificationLevel, status));

    public void RecordPayment(FraudPaymentActivity activity) =>
        _payments.GetOrAdd(activity.AccountId, _ => new ConcurrentQueue<FraudPaymentActivity>())
            .Enqueue(activity);

    public Task<FraudAccountSnapshot?> GetAccountAsync(
        Guid accountId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(_accounts.TryGetValue(accountId, out var account) ? account : null);

    public Task<IReadOnlyList<FraudPaymentActivity>> GetPaymentsSinceAsync(
        Guid accountId, DateTimeOffset since, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<FraudPaymentActivity>>(
            _payments.TryGetValue(accountId, out var q)
                ? q.Where(p => p.CreatedAt >= since).ToArray()
                : Array.Empty<FraudPaymentActivity>());
}