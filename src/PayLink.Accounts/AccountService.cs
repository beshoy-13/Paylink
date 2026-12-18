using System.Security.Cryptography;

using PayLink.SharedKernel;
using PayLink.SharedKernel.Auditing;

namespace PayLink.Accounts;

internal sealed class AccountService : IAccountService
{
    private const int PasswordHashIterations = 210_000;

    private readonly IAccountRepository _accounts;
    private readonly IAuditLogger _audit;
    private readonly ICurrentActor _actor;
    private readonly TimeProvider _clock;

    public AccountService(
        IAccountRepository accounts, IAuditLogger audit, ICurrentActor actor, TimeProvider clock)
        => (_accounts, _audit, _actor, _clock) = (accounts, audit, actor, clock);

    public async Task<Result<AccountView>> RegisterAsync(RegisterAccountCommand cmd, CancellationToken ct)
    {
        if (cmd.Role is not (AccountRole.Customer or AccountRole.Agent))
            return Result.Fail<AccountView>("account.role_not_allowed",
                "Only Customer and Agent accounts can be self-registered.");

        var email = cmd.Email.Trim().ToLowerInvariant();
        var phone = cmd.PhoneNumber.Trim();

        if (await _accounts.EmailOrPhoneExistsAsync(email, phone, ct))
            return Result.Fail<AccountView>("account.duplicate",
                "An account with this email or phone number already exists.");

        var account = new Account(
            Guid.NewGuid(), cmd.FullName, email, phone,
            HashPassword(cmd.Password),
            cmd.Role, VerificationLevel.Basic, AccountStatus.Active, _clock.GetUtcNow());

        var wallet = new Wallet(Guid.NewGuid(), account.Id, 0);
        _accounts.Add(account, wallet);

        Audit("account.registered", account.Id, $"Registered as {cmd.Role}", actorOverride: account.Id);
        await _accounts.SaveChangesAsync(ct);              // account + wallet + audit in ONE save

        return Result.Ok(ToView(account));
    }

    public async Task<Result<AccountView>> GetAsync(Guid id, CancellationToken ct)
    {
        var account = await _accounts.FindAsync(id, ct);
        return account is null ? NotFound<AccountView>() : Result.Ok(ToView(account));
    }

    public async Task<Result<AccountView>> UpgradeToVerifiedAsync(Guid id, CancellationToken ct)
    {
        var account = await _accounts.FindAsync(id, ct);
        if (account is null) return NotFound<AccountView>();

        account.Verify();
        Audit("account.verified", id, "Upgraded to Verified");
        await _accounts.SaveChangesAsync(ct);
        return Result.Ok(ToView(account));
    }

    public async Task<Result> BlockAsync(Guid id, string reason, CancellationToken ct)
    {
        var account = await _accounts.FindAsync(id, ct);
        if (account is null) return NotFound();

        account.Block();
        Audit("account.blocked", id, reason);
        await _accounts.SaveChangesAsync(ct);
        return Result.Ok();
    }

    public async Task<Result> UnblockAsync(Guid id, CancellationToken ct)
    {
        var account = await _accounts.FindAsync(id, ct);
        if (account is null) return NotFound();

        account.Unblock();
        Audit("account.unblocked", id, "Unblocked");
        await _accounts.SaveChangesAsync(ct);
        return Result.Ok();
    }

    private void Audit(string eventType, Guid accountId, string details, Guid? actorOverride = null)
        => _audit.Record(new AuditEvent(
            Guid.NewGuid(), actorOverride ?? _actor.ActorAccountId,
            eventType, "Account", accountId, details, _clock.GetUtcNow()));

    private static string HashPassword(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(
            password, salt, PasswordHashIterations, HashAlgorithmName.SHA256, 32);
        return $"{PasswordHashIterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";
    }

    private static AccountView ToView(Account a) => new(
        a.Id, a.FullName, a.Email, a.PhoneNumber, a.Role,
        a.VerificationLevel, a.Status, a.CreatedAt);

    private static Result NotFound() => Result.Fail("account.not_found", "Account not found.");
    private static Result<T> NotFound<T>() => Result.Fail<T>("account.not_found", "Account not found.");
}