namespace PayLink.Payments;

/// <summary>
/// Resolves the wallet that belongs to an account. Wallet operations are
/// keyed by wallet id, so the payment flow needs this lookup before it can
/// place a hold. The Accounts module owns the account/wallet relationship.
/// </summary>
public interface IWalletLocator
{
    /// <returns>The wallet id, or <c>null</c> when the account has no wallet.</returns>
    Task<Guid?> FindWalletIdAsync(
        Guid accountId,
        CancellationToken cancellationToken = default);
}