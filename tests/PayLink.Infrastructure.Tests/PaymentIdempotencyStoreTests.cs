using Microsoft.EntityFrameworkCore;

using PayLink.Infrastructure.Persistence;
using PayLink.Infrastructure.Persistence.Repositories;
using PayLink.Payments;
using PayLink.SharedKernel;

namespace PayLink.Infrastructure.Tests;

/// <summary>
/// These tests need a real PostgreSQL server; set PAYLINK_TEST_DB to run them.
/// Without it the tests return early, so a machine without a database stays green.
/// </summary>
public class PaymentIdempotencyStoreTests
{
    private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task TryStartAsync_SecondEntryWithSameAccountAndKey_IsRejected()
    {
        if (!PostgresTestDatabase.IsAvailable)
        {
            return;
        }

        await PostgresTestDatabase.ResetAsync();
        var accountId = Guid.NewGuid();

        await using (var context = PostgresTestDatabase.CreateContext())
        {
            var store = new EfPaymentIdempotencyStore(context);
            Assert.True(await store.TryStartAsync(CreateEntry(accountId, "key-1")));
        }

        await using (var context = PostgresTestDatabase.CreateContext())
        {
            var store = new EfPaymentIdempotencyStore(context);
            Assert.False(await store.TryStartAsync(CreateEntry(accountId, "key-1")));
        }

        await using var verifyContext = PostgresTestDatabase.CreateContext();
        Assert.Equal(1, await verifyContext.Set<PaymentIdempotency>().CountAsync());
        Assert.Equal(1, await verifyContext.Set<Payment>().CountAsync());
    }

    [Fact]
    public async Task TryStartAsync_SameKeyForDifferentAccounts_IsAllowed()
    {
        if (!PostgresTestDatabase.IsAvailable)
        {
            return;
        }

        await PostgresTestDatabase.ResetAsync();

        await using var context = PostgresTestDatabase.CreateContext();
        var store = new EfPaymentIdempotencyStore(context);

        Assert.True(await store.TryStartAsync(CreateEntry(Guid.NewGuid(), "key-1")));
        Assert.True(await store.TryStartAsync(CreateEntry(Guid.NewGuid(), "key-1")));
        Assert.Equal(2, await context.Set<PaymentIdempotency>().CountAsync());
    }

    [Fact]
    public async Task ExecuteAsync_DuplicateRequest_ReturnsTheSamePaymentOnce()
    {
        if (!PostgresTestDatabase.IsAvailable)
        {
            return;
        }

        await PostgresTestDatabase.ResetAsync();

        await using var context = PostgresTestDatabase.CreateContext();
        var service = new PaymentIdempotencyService(
            new EfPaymentIdempotencyStore(context));
        var request = CreateRequest(Guid.NewGuid());

        var first = await service.ExecuteAsync(
            request,
            (_, _) => Task.CompletedTask);
        var second = await service.ExecuteAsync(
            request,
            (_, _) => Task.CompletedTask);

        Assert.Equal(first.Payment.Id, second.Payment.Id);
        Assert.Equal(1, await context.Set<Payment>().CountAsync());
        Assert.Equal(1, await context.Set<PaymentIdempotency>().CountAsync());
    }

    [Fact]
    public async Task ExecuteAsync_SameKeyWithDifferentAmount_ThrowsConflict()
    {
        if (!PostgresTestDatabase.IsAvailable)
        {
            return;
        }

        await PostgresTestDatabase.ResetAsync();

        await using var context = PostgresTestDatabase.CreateContext();
        var service = new PaymentIdempotencyService(
            new EfPaymentIdempotencyStore(context));
        var accountId = Guid.NewGuid();

        await service.ExecuteAsync(
            CreateRequest(accountId),
            (_, _) => Task.CompletedTask);

        await Assert.ThrowsAsync<IdempotencyConflictException>(() =>
            service.ExecuteAsync(
                CreateRequest(accountId, amount: 99m),
                (_, _) => Task.CompletedTask));
    }

    [Fact]
    public async Task CompleteAsync_MarksTheEntryCompleted()
    {
        if (!PostgresTestDatabase.IsAvailable)
        {
            return;
        }

        await PostgresTestDatabase.ResetAsync();

        await using var context = PostgresTestDatabase.CreateContext();
        var store = new EfPaymentIdempotencyStore(context);
        var entry = CreateEntry(Guid.NewGuid(), "key-1");

        Assert.True(await store.TryStartAsync(entry));
        await store.CompleteAsync(entry.AccountId, entry.Key, entry.PaymentId);

        context.ChangeTracker.Clear();
        var stored = await store.FindAsync(entry.AccountId, entry.Key);

        Assert.NotNull(stored);
        Assert.Equal(PaymentIdempotencyStatus.Completed, stored.Status);
    }

    [Fact]
    public async Task InProgressClaim_IsStaleOnlyAfterTheAllowedWindow()
    {
        var entry = CreateEntry(Guid.NewGuid(), "key-1");
        var now = entry.CreatedAt;

        Assert.False(entry.IsStale(now, StaleAfter));
        Assert.False(entry.IsStale(now.AddSeconds(10), StaleAfter));
        Assert.True(entry.IsStale(now.AddSeconds(31), StaleAfter));

        entry.Reclaim(now.AddSeconds(31));
        Assert.False(entry.IsStale(now.AddSeconds(40), StaleAfter));

        entry.MarkCompleted();
        Assert.False(entry.IsStale(now.AddHours(1), StaleAfter));
    }

    private static PaymentIdempotencyRequest CreateRequest(
        Guid accountId,
        decimal amount = 100m) =>
        new(
            accountId,
            "key-1",
            null,
            Guid.NewGuid(),
            Money.Of(amount),
            Money.Of(1m),
            Money.Of(amount + 1m));

    private static PaymentIdempotency CreateEntry(Guid accountId, string key)
    {
        var payment = new Payment(
            Guid.NewGuid(),
            accountId,
            null,
            Guid.NewGuid(),
            Money.Of(100m),
            Money.Of(1m),
            Money.Of(101m),
            DateTimeOffset.UtcNow);

        return new PaymentIdempotency(
            accountId,
            key,
            "FINGERPRINT",
            payment,
            payment.CreatedAt);
    }
}