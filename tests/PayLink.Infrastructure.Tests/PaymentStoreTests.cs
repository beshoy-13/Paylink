using Microsoft.EntityFrameworkCore;

using PayLink.Infrastructure.Repositories;
using PayLink.Payments;
using PayLink.SharedKernel;

namespace PayLink.Infrastructure.Tests;

[Collection("Postgres")]
public class PaymentStoreTests(PostgresFixture postgres)
{
    [Fact]
    public async Task SaveAsync_PersistsTrackedAndDetachedStatusChanges()
    {
        var payment = new Payment(
            Guid.NewGuid(),
            Guid.NewGuid(),
            null,
            Guid.NewGuid(),
            Money.Of(350m),
            Money.Of(2.50m),
            Money.Of(352.50m),
            DateTimeOffset.UtcNow);

        var entry = new PaymentIdempotency(
            payment.AccountId,
            $"key-{Guid.NewGuid():N}",
            "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF",
            payment,
            payment.CreatedAt);

        // The idempotency claim inserts the payment, which stays tracked in
        // this context. The first orchestration save then updates it.
        await using (var db = postgres.CreateDbContext())
        {
            Assert.True(await new EfPaymentIdempotencyStore(db).TryStartAsync(entry));

            payment.TransitionTo(PaymentStatus.FundsHeld);
            await new EfPaymentStore(db).SaveAsync(payment);
        }

        await AssertStatusAsync(payment.Id, PaymentStatus.FundsHeld);

        // A no-tracking read produces a detached payment. The store attaches
        // it and persists the new status.
        await using (var db = postgres.CreateDbContext())
        {
            var detached = await db.Set<Payment>()
                .AsNoTracking()
                .SingleAsync(p => p.Id == payment.Id);

            detached.TransitionTo(PaymentStatus.SentToBiller);
            await new EfPaymentStore(db).SaveAsync(detached);
        }

        await AssertStatusAsync(payment.Id, PaymentStatus.SentToBiller);

        // A normally tracked payment goes through the regular SaveChanges path.
        await using (var db = postgres.CreateDbContext())
        {
            var tracked = await db.Set<Payment>()
                .SingleAsync(p => p.Id == payment.Id);

            tracked.TransitionTo(PaymentStatus.Unknown);
            await new EfPaymentStore(db).SaveAsync(tracked);
        }

        await AssertStatusAsync(payment.Id, PaymentStatus.Unknown);
    }

    private async Task AssertStatusAsync(Guid paymentId, PaymentStatus expected)
    {
        await using var db = postgres.CreateDbContext();

        var stored = await db.Set<Payment>()
            .AsNoTracking()
            .SingleAsync(p => p.Id == paymentId);

        Assert.Equal(expected, stored.Status);
    }
}