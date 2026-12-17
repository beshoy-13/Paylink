namespace PayLink.Accounts;

internal sealed class Wallet
{
    private Wallet()
    {
    }

    public Wallet(Guid id, Guid accountId, int version)
    {
        Id = id;
        AccountId = accountId;
        Version = version;

    }

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public int Version { get; private set; }
    public void Touch() => Version++;
}