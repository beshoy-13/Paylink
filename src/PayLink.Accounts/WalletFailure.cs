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
    AmountMismatch,
    InvalidAmount,
    AgentNotFound,
    CardDeclined,
    AgentInsufficientFunds
}