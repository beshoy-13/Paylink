namespace PayLink.Accounts;

// The outcome of a wallet operation: whether it worked, and why not if it failed.
// Use Success() and Failed(reason) instead of calling the constructor directly.
public record WalletResult(bool Succeeded, WalletFailure Failure = WalletFailure.None)
{
    public static WalletResult Success() => new(true);
    public static WalletResult Failed(WalletFailure failure) => new(false, failure);
}
