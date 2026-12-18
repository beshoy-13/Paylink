namespace PayLink.Accounts;

public enum AccountRole
{
    Customer,
    Agent,
    Support,
    Admin,
    System
}

public enum VerificationLevel
{
    Basic,
    Verified
}

public enum AccountStatus
{
    Active,
    Blocked
}

internal sealed class Account
{
    private Account()
    {
    }

    public Account(
        Guid id,
        string fullName,
        string email,
        string phoneNumber,
        string passwordHash,
        AccountRole role,
        VerificationLevel verificationLevel,
        AccountStatus status,
        DateTimeOffset createdAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fullName);
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(phoneNumber);
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);

        Id = id;
        FullName = fullName.Trim();
        Email = email.Trim();
        PhoneNumber = phoneNumber.Trim();
        PasswordHash = passwordHash;
        Role = role;
        VerificationLevel = verificationLevel;
        Status = status;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }
    public string FullName { get; private set; } = string.Empty;
    public string Email { get; private set; } = string.Empty;
    public string PhoneNumber { get; private set; } = string.Empty;
    public string PasswordHash { get; private set; } = string.Empty;
    public AccountRole Role { get; private set; }
    public VerificationLevel VerificationLevel { get; private set; }
    public AccountStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public Wallet? Wallet { get; private set; }

    public void Verify() => VerificationLevel = VerificationLevel.Verified;
    public void Block() => Status = AccountStatus.Blocked;
    public void Unblock() => Status = AccountStatus.Active;
    public void UpdatePasswordHash(string passwordHash) => PasswordHash = passwordHash;
}