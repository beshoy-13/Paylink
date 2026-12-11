namespace PayLink.Accounts;

internal sealed class Wallet
{
    private Wallet()
    {
    }

    public Wallet(Guid id, Guid accountId)
    {
        Id = id;
        AccountId = accountId;
    }

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
}