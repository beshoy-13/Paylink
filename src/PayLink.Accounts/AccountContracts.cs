using PayLink.SharedKernel;

namespace PayLink.Accounts;

public sealed record AccountView(
    Guid Id,
    string FullName,
    string Email,
    string PhoneNumber,
    AccountRole Role,
    VerificationLevel VerificationLevel,
    AccountStatus Status,
    DateTimeOffset CreatedAt);

public sealed record RegisterAccountCommand(
    string FullName,
    string Email,
    string PhoneNumber,
    string Password,
    AccountRole Role);

public sealed record LoginCommand(string Email, string Password);

public sealed record AuthenticatedAccount(Guid Id, string Email, AccountRole Role);

public interface IAccountService
{
    Task<Result<AuthenticatedAccount>> AuthenticateAsync(LoginCommand command, CancellationToken ct);
    Task<Result<AccountView>> RegisterAsync(RegisterAccountCommand command, CancellationToken ct);
    Task<Result<AccountView>> GetAsync(Guid id, CancellationToken ct);
    Task<Result<AccountView>> UpgradeToVerifiedAsync(Guid id, CancellationToken ct);
    Task<Result> BlockAsync(Guid id, string reason, CancellationToken ct);
    Task<Result> UnblockAsync(Guid id, CancellationToken ct);
}