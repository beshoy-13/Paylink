using Microsoft.EntityFrameworkCore;

using PayLink.Accounts;
using PayLink.Infrastructure.Repositories;
using PayLink.SharedKernel;
using PayLink.SharedKernel.Auditing;

namespace PayLink.Infrastructure.Tests;

[Collection("Postgres")]
public class AuditEventTests(PostgresFixture postgres)
{
    [Fact]
    public async Task TopUp_Success_RecordsOneEventEvenWhenRepeated()
    {
        var (accountId, walletId) = await SeedAsync();
        var topUpId = Guid.NewGuid();

        await CardAsync(topUpId, walletId, "tok_ok");
        await CardAsync(topUpId, walletId, "tok_ok");

        var audit = Assert.Single(await EventsAsync(topUpId));
        Assert.Equal("TopUpCompleted", audit.EventType);
        Assert.Equal(accountId, audit.ActorAccountId);
        Assert.Null(audit.Details);
    }

    [Fact]
    public async Task TopUp_Declined_RecordsTheReason()
    {
        var (_, walletId) = await SeedAsync();
        var topUpId = Guid.NewGuid();

        await CardAsync(topUpId, walletId, SimulatedCardGateway.DeclinedToken);

        var audit = Assert.Single(await EventsAsync(topUpId));
        Assert.Equal("TopUpFailed", audit.EventType);
        Assert.Contains("CardDeclined", audit.Details);
    }

    [Fact]
    public async Task Hold_PlaceAndRelease_RecordsBothEvents()
    {
        var (_, walletId) = await SeedAsync();
        await CardAsync(Guid.NewGuid(), walletId, "tok_ok");
        var paymentId = Guid.NewGuid();

        await using (var db = postgres.CreateDbContext())
            await Service(db).PlaceHoldAsync(walletId, paymentId, Money.Of(20m));
        await using (var db = postgres.CreateDbContext())
            await Service(db).ReleaseHoldAsync(paymentId);

        var types = (await EventsAsync(paymentId)).Select(e => e.EventType).Order();
        Assert.Equal(["HoldPlaced", "HoldReleased"], types);
    }

    /*  --- Helpers ---  */
    private static WalletService Service(Persistence.PayLinkDbContext db)
        => new(new WalletRepository(db), new EfAuditLogger(db));

    private async Task<(Guid AccountId, Guid WalletId)> SeedAsync()
    {
        var (account, wallet) = WalletBalanceTests.NewAccountWithWallet();
        await using var db = postgres.CreateDbContext();
        db.AddRange(account, wallet);
        await db.SaveChangesAsync();
        return (account.Id, wallet.Id);
    }

    private async Task CardAsync(Guid topUpId, Guid walletId, string token)
    {
        await using var db = postgres.CreateDbContext();
        await Service(db).TopUpAsync(topUpId, walletId, Money.Of(50m), TopUpMethod.Card, null, token);
    }

    private async Task<List<AuditEvent>> EventsAsync(Guid entityId)
    {
        await using var db = postgres.CreateDbContext();
        return await db.Set<AuditEvent>().Where(e => e.EntityId == entityId).ToListAsync();
    }
}