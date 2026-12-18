namespace PayLink.Accounts;

internal interface IAccountRepository
{
    Task<Account?> FindAsync(Guid id, CancellationToken ct);
    Task<Account?> FindByEmailAsync(string email, CancellationToken ct);
    Task<bool> EmailOrPhoneExistsAsync(string email, string phoneNumber, CancellationToken ct);
    void Add(Account account, Wallet wallet);          // marks for saving, does not save
    Task SaveChangesAsync(CancellationToken ct);
}