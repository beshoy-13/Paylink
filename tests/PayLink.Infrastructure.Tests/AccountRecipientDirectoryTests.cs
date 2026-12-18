using PayLink.Accounts;
using PayLink.Infrastructure.Notifications;
using PayLink.Notifications;

namespace PayLink.Infrastructure.Tests;

[Collection("Postgres")]
public sealed class AccountRecipientDirectoryTests(PostgresFixture postgres)
{
    [Fact]
    public async Task FindAsync_ReturnsSimulatedPushTokenWhenEnabled()
    {
        var (account, _) = WalletBalanceTests.NewAccountWithWallet();
        await using var db = postgres.CreateDbContext();
        db.Add(account);
        await db.SaveChangesAsync();

        var directory = new AccountRecipientDirectory(db, new NotificationOptions());

        RecipientContact? contact = await directory.FindAsync(account.Id);

        Assert.NotNull(contact);
        Assert.Equal(account.PhoneNumber, contact.PhoneNumber);
        Assert.Equal($"device-{account.Id}", contact.PushToken);
        Assert.Equal(account.Email, contact.Email);
    }

    [Fact]
    public async Task FindAsync_OmitsSimulatedPushTokenWhenDisabled()
    {
        var (account, _) = WalletBalanceTests.NewAccountWithWallet();
        await using var db = postgres.CreateDbContext();
        db.Add(account);
        await db.SaveChangesAsync();

        var directory = new AccountRecipientDirectory(
            db,
            new NotificationOptions { SimulatePushTokens = false });

        RecipientContact? contact = await directory.FindAsync(account.Id);

        Assert.NotNull(contact);
        Assert.Null(contact.PushToken);
    }
}