namespace PayLink.Accounts;

public record WalletOwner(Guid AccountId, bool IsAgent, bool IsBlocked);