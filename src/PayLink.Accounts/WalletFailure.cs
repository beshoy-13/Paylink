namespace PayLink.Accounts;

// Why a wallet operation failed. Add new values at the end only.
public enum WalletFailure
{
    None,
    InsufficientFunds,
    WalletNotFound,
    HoldNotFound,
    HoldAlreadyReleased,
    HoldAlreadyCompleted,
    HoldMismatch,
    AmountMismatch,
    InvalidAmount,
    AgentNotFound,
    CardDeclined,
    AgentInsufficientFunds,
    ConcurrentUpdate,
    AccountBlocked,
    NotAnAgent,
    TopUpMismatch
}