using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

using PayLink.Accounts;
using PayLink.Infrastructure.Persistence;

namespace PayLink.Infrastructure.Bootstrap;

public sealed class AdminAccountSeeder(
    IDbContextFactory<PayLinkDbContext> dbContextFactory,
    IConfiguration configuration,
    TimeProvider clock)
{
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        // Existing administrators are authoritative. In particular, do not require or
        // inspect the bootstrap credentials once provisioning has already happened.
        if (await db.Set<Account>().AnyAsync(a => a.Role == AccountRole.Admin, cancellationToken))
            return;

        var email = configuration["ADMIN_EMAIL"]?.Trim().ToLowerInvariant();
        var password = configuration["ADMIN_PASSWORD"];
        ValidateConfiguration(email, password);

        var account = new Account(
            Guid.NewGuid(),
            "PayLink Administrator",
            email!,
            $"admin:{email}",
            PasswordHasher.HashPassword(password!),
            AccountRole.Admin,
            VerificationLevel.Verified,
            AccountStatus.Active,
            clock.GetUtcNow());

        db.Set<Account>().Add(account);
        db.Set<Wallet>().Add(new Wallet(Guid.NewGuid(), account.Id, 0));
        await db.SaveChangesAsync(cancellationToken);
    }

    private static void ValidateConfiguration(string? email, string? password)
    {
        if (string.IsNullOrWhiteSpace(email))
            throw new InvalidOperationException(
                "Initial Admin provisioning requires ADMIN_EMAIL to be set to a valid email address.");

        try
        {
            _ = new System.Net.Mail.MailAddress(email);
        }
        catch (FormatException)
        {
            throw new InvalidOperationException(
                "Initial Admin provisioning requires ADMIN_EMAIL to be a valid email address.");
        }

        if (string.IsNullOrWhiteSpace(password) || password.Length < 8)
            throw new InvalidOperationException(
                "Initial Admin provisioning requires ADMIN_PASSWORD to be set to at least 8 characters.");
    }
}
