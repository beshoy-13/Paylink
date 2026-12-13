namespace PayLink.Accounts;

/// <summary>
/// Finds the wallet of an account. The payment flow needs it before it can
/// place a hold, because wallet operations take a wallet id.
/// </summary>
public interface IWalletLocator
{
    /// <summary>Returns null when the account has no wallet.</summary>
    Task<Guid?> FindWalletIdAsync(
        Guid accountId,
        CancellationToken cancellationToken = default);
}