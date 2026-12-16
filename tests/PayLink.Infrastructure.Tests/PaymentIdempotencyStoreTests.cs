using Microsoft.EntityFrameworkCore;

using PayLink.Infrastructure.Repositories;
using PayLink.Payments;
using PayLink.SharedKernel;

namespace PayLink.Infrastructure.Tests;

[Collection("Postgres")]
public class PaymentIdempotencyStoreTests(PostgresFixture postgres)
{
    [Fact]
    public async Task TryStartAsync_PersistsEntryAndLinkedPayment()
    {
        var entry = CreateEntry(Guid.NewGuid(), UniqueKey());

        await using (var db = postgres.CreateDbContext())
        {
            var store = new EfPaymentIdempotencyStore(db);

            Assert.True(await store.TryStartAsync(entry));
        }

        await using var readDb = postgres.CreateDbContext();
        var stored = await readDb.Set<PaymentIdempotency>()
            .Include(x => x.Payment)
            .SingleAsync(x => x.AccountId == entry.AccountId && x.Key == entry.Key);

        Assert.Equal(entry.RequestFingerprint, stored.RequestFingerprint);
        Assert.Equal(entry.PaymentId, stored.PaymentId);
        Assert.Equal(PaymentIdempotencyStatus.InProgress, stored.Status);
        Assert.Equal(
            entry.CreatedAt.ToUnixTimeMilliseconds(),
            stored.CreatedAt.ToUnixTimeMilliseconds());
        Assert.Equal(entry.PaymentId, stored.Payment.Id);
        Assert.Equal(entry.Payment.Amount, stored.Payment.Amount);
        Assert.Equal(PaymentStatus.Initiated, stored.Payment.Status);
    }

    [Fact]
    public async Task TryStartAsync_DuplicateAccountAndKey_IsRejectedByPostgres()
    {
        var accountId = Guid.NewGuid();
        var key = UniqueKey();
        var first = CreateEntry(accountId, key);
        var duplicate = CreateEntry(accountId, key);

        await using (var db = postgres.CreateDbContext())
        {
            var store = new EfPaymentIdempotencyStore(db);

            Assert.True(await store.TryStartAsync(first));
        }

        await using (var db = postgres.CreateDbContext())
        {
            var store = new EfPaymentIdempotencyStore(db);

            Assert.False(await store.TryStartAsync(duplicate));
        }

        await using var readDb = postgres.CreateDbContext();

        Assert.Equal(1, await readDb.Set<PaymentIdempotency>()
            .CountAsync(x => x.AccountId == accountId && x.Key == key));
        Assert.True(await readDb.Set<Payment>()
            .AnyAsync(p => p.Id == first.PaymentId));
        Assert.False(await readDb.Set<Payment>()
            .AnyAsync(p => p.Id == duplicate.PaymentId));
    }

    [Fact]
    public async Task TryStartAsync_SameKeyForDifferentAccounts_IsAllowed()
    {
        var key = UniqueKey();
        var first = CreateEntry(Guid.NewGuid(), key);
        var second = CreateEntry(Guid.NewGuid(), key);

        await using var db = postgres.CreateDbContext();
        var store = new EfPaymentIdempotencyStore(db);

        Assert.True(await store.TryStartAsync(first));
        Assert.True(await store.TryStartAsync(second));

        Assert.Equal(2, await db.Set<PaymentIdempotency>()
            .CountAsync(x => x.Key == key));
    }

    [Fact]
    public async Task ExecuteAsync_SameKeyAndFingerprint_ReturnsExistingPaymentOnce()
    {
        var request = CreateRequest(Guid.NewGuid(), UniqueKey());
        var processingCount = 0;

        await using var db = postgres.CreateDbContext();
        var service = new PaymentIdempotencyService(
            new EfPaymentIdempotencyStore(db));

        var first = await service.ExecuteAsync(request, (_, _) =>
        {
            processingCount++;
            return Task.CompletedTask;
        });
        var duplicate = await service.ExecuteAsync(request, (_, _) =>
        {
            processingCount++;
            return Task.CompletedTask;
        });

        Assert.Equal(first.Payment.Id, duplicate.Payment.Id);
        Assert.Equal(PaymentIdempotencyStatus.Completed, duplicate.Status);
        Assert.Equal(1, processingCount);

        db.ChangeTracker.Clear();
        Assert.Equal(1, await db.Set<PaymentIdempotency>()
            .CountAsync(x => x.AccountId == request.AccountId && x.Key == request.Key));
        Assert.Equal(1, await db.Set<Payment>()
            .CountAsync(p => p.Id == first.Payment.Id));
    }

    [Fact]
    public async Task ExecuteAsync_SameKeyWithDifferentFingerprint_ThrowsConflict()
    {
        var accountId = Guid.NewGuid();
        var key = UniqueKey();
        var request = CreateRequest(accountId, key);

        await using var db = postgres.CreateDbContext();
        var service = new PaymentIdempotencyService(
            new EfPaymentIdempotencyStore(db));

        await service.ExecuteAsync(request, (_, _) => Task.CompletedTask);

        await Assert.ThrowsAsync<IdempotencyConflictException>(() =>
            service.ExecuteAsync(
                CreateRequest(accountId, key, amount: 99m),
                (_, _) => Task.CompletedTask));

        db.ChangeTracker.Clear();
        Assert.Equal(1, await db.Set<PaymentIdempotency>()
            .CountAsync(x => x.AccountId == accountId && x.Key == key));
    }

    [Fact]
    public async Task TryStartAsync_ConcurrentClaimants_ExactlyOneWins()
    {
        const int concurrentClaimants = 8;

        var accountId = Guid.NewGuid();
        var key = UniqueKey();
        var entries = Enumerable.Range(0, concurrentClaimants)
            .Select(_ => CreateEntry(accountId, key))
            .ToArray();
        var start = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var attempts = entries.Select(async entry =>
        {
            await using var db = postgres.CreateDbContext();
            var store = new EfPaymentIdempotencyStore(db);

            await start.Task;
            return await store.TryStartAsync(entry);
        }).ToArray();

        start.SetResult();
        var results = await Task.WhenAll(attempts);

        Assert.Equal(1, results.Count(claimed => claimed));

        await using var readDb = postgres.CreateDbContext();

        var stored = await readDb.Set<PaymentIdempotency>()
            .SingleAsync(x => x.AccountId == accountId && x.Key == key);
        var winningEntry = entries[Array.IndexOf(results, true)];

        Assert.Equal(winningEntry.PaymentId, stored.PaymentId);
        Assert.True(await readDb.Set<Payment>()
            .AnyAsync(p => p.Id == stored.PaymentId));

        foreach (var losingEntry in entries.Where(entry => entry.PaymentId != stored.PaymentId))
        {
            Assert.False(await readDb.Set<Payment>()
                .AnyAsync(p => p.Id == losingEntry.PaymentId));
        }
    }

    [Fact]
    public async Task FindAsync_AndCompleteAsync_UpdateExistingEntryStatus()
    {
        var entry = CreateEntry(Guid.NewGuid(), UniqueKey());

        await using (var db = postgres.CreateDbContext())
        {
            var writer = new EfPaymentIdempotencyStore(db);

            Assert.True(await writer.TryStartAsync(entry));
            await writer.CompleteAsync(entry.AccountId, entry.Key, entry.PaymentId);
        }

        await using var readDb = postgres.CreateDbContext();
        var store = new EfPaymentIdempotencyStore(readDb);
        var stored = await store.FindAsync(entry.AccountId, entry.Key);

        Assert.NotNull(stored);
        Assert.Equal(PaymentIdempotencyStatus.Completed, stored.Status);
        Assert.Equal(entry.PaymentId, stored.PaymentId);
        Assert.Equal(entry.PaymentId, stored.Payment.Id);
    }

    [Fact]
    public async Task TryStartAsync_UnrelatedUniqueViolation_IsNotSwallowed()
    {
        var first = CreateEntry(Guid.NewGuid(), UniqueKey());

        await using (var seedDb = postgres.CreateDbContext())
        {
            var seeder = new EfPaymentIdempotencyStore(seedDb);
            Assert.True(await seeder.TryStartAsync(first));
        }

        await using var db = postgres.CreateDbContext();
        var payment = await db.Set<Payment>().SingleAsync(p => p.Id == first.PaymentId);
        var second = new PaymentIdempotency(
            Guid.NewGuid(),
            UniqueKey(),
            first.RequestFingerprint,
            payment,
            payment.CreatedAt);
        var store = new EfPaymentIdempotencyStore(db);

        // The (AccountId, Key) claim is unique, but PaymentId is also unique.
        // This violation is not the expected duplicate-key claim and must
        // surface instead of being translated into a duplicate request.
        await Assert.ThrowsAsync<DbUpdateException>(
            () => store.TryStartAsync(second));
    }

    private static PaymentIdempotencyRequest CreateRequest(
        Guid accountId,
        string key,
        decimal amount = 100m) =>
        new(
            accountId,
            key,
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
            "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF",
            payment,
            payment.CreatedAt);
    }

    private static string UniqueKey() => $"key-{Guid.NewGuid():N}";
}