using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

using Npgsql;

using PayLink.Accounts;
using PayLink.BillerIntegration;
using PayLink.Fees;
using PayLink.Infrastructure.Persistence;
using PayLink.Infrastructure.Repositories;
using PayLink.Payments;
using PayLink.SharedKernel;
using PayLink.SharedKernel.Events;

namespace PayLink.Infrastructure.Tests;

[Collection("Postgres")]
public class PaymentRecoveryMigrationTests(PostgresFixture postgres)
{
    private const string BeforeRecoveryMigration = "20261217152730_AlignMassTransitOutboxForV8";

    [Fact]
    public async Task RecoveryMigration_BackfillsOldUnknownAndUnreleasedFailedPaymentsAndIgnoresOtherStatuses()
    {
        string databaseName = $"paylink_recovery_migration_{Guid.NewGuid():N}";
        var adminBuilder = new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
        {
            Database = "postgres"
        };
        await ExecuteAsync(adminBuilder.ConnectionString, $"CREATE DATABASE \"{databaseName}\";");

        var testBuilder = new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
        {
            Database = databaseName
        };
        var options = new DbContextOptionsBuilder<PayLinkDbContext>()
            .UseNpgsql(testBuilder.ConnectionString)
            .Options;

        try
        {
            Guid accountId = Guid.NewGuid();
            Guid walletId = Guid.NewGuid();
            Guid billerServiceId = Guid.NewGuid();
            DateTimeOffset oldTime = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

            Guid unknownId = Guid.NewGuid();
            Guid failedWithHeldHoldId = Guid.NewGuid();
            Guid failedWithReleasedHoldId = Guid.NewGuid();
            Guid completedId = Guid.NewGuid();
            Guid refundedId = Guid.NewGuid();
            Guid rejectedId = Guid.NewGuid();

            await using (var oldDb = new PayLinkDbContext(options))
            {
                await oldDb.GetService<IMigrator>().MigrateAsync(BeforeRecoveryMigration);

                await SeedAccountAndWalletAsync(oldDb, accountId, walletId, oldTime);
                await SeedPaymentAsync(oldDb, unknownId, accountId, billerServiceId, "Unknown", oldTime);
                await SeedPaymentAsync(oldDb, failedWithHeldHoldId, accountId, billerServiceId, "Failed", oldTime);
                await SeedPaymentAsync(oldDb, failedWithReleasedHoldId, accountId, billerServiceId, "Failed", oldTime);
                await SeedPaymentAsync(oldDb, completedId, accountId, billerServiceId, "Completed", oldTime);
                await SeedPaymentAsync(oldDb, refundedId, accountId, billerServiceId, "Refunded", oldTime);
                await SeedPaymentAsync(oldDb, rejectedId, accountId, billerServiceId, "Rejected", oldTime);
                await SeedHoldAsync(oldDb, walletId, failedWithHeldHoldId, "Held", oldTime);
                await SeedHoldAsync(oldDb, walletId, failedWithReleasedHoldId, "Released", oldTime);

                await oldDb.Database.MigrateAsync();
            }

            // Verify the migration data update.
            await using (var verifyDb = new PayLinkDbContext(options))
            {
                Dictionary<Guid, Payment> stored = (await verifyDb.Set<Payment>()
                    .AsNoTracking()
                    .ToListAsync())
                    .ToDictionary(payment => payment.Id);

                Assert.NotNull(stored[unknownId].UnknownAt);
                Assert.NotNull(stored[unknownId].NextRecoveryAt);
                Assert.Equal(0, stored[unknownId].RecoveryAttempts);

                Assert.NotNull(stored[failedWithHeldHoldId].NextRecoveryAt);
                Assert.Null(stored[failedWithReleasedHoldId].NextRecoveryAt);
                Assert.Null(stored[completedId].NextRecoveryAt);
                Assert.Null(stored[refundedId].NextRecoveryAt);
                Assert.Null(stored[rejectedId].NextRecoveryAt);
            }

            // Both eligible old payments are picked up and resolved through
            // their correct path after the migration.
            var adapter = new MigrationTestAdapter();
            adapter.QueueResponse(BillerPaymentStatus.Succeeded);
            var wallet = new MigrationTestWallet();
            var events = new MigrationTestEventPublisher();

            await using (var recoveryDb = new PayLinkDbContext(options))
            {
                var service = new PaymentRecoveryService(
                    new EfPaymentStore(recoveryDb),
                    new MigrationTestCatalog(billerServiceId),
                    new MigrationTestAdapterFactory(adapter),
                    wallet,
                    new MigrationTestFeeCalculation(),
                    new MigrationTestTimeProvider(DateTimeOffset.UtcNow.AddSeconds(1)),
                    new PaymentProcessingOptions(),
                    new PaymentRecoveryOptions(),
                    eventPublisher: events,
                    workerId: "migration-test-worker");

                Assert.Equal(2, await service.RecoverDuePaymentsAsync());
            }

            Assert.Equal(1, adapter.StatusCalls);
            Assert.Equal(1, wallet.CompleteCalls);
            Assert.Equal(1, wallet.ReleaseCalls);
            Assert.Equal(2, events.Events.Count);

            await using (var finalDb = new PayLinkDbContext(options))
            {
                Dictionary<Guid, Payment> stored = (await finalDb.Set<Payment>()
                    .AsNoTracking()
                    .ToListAsync())
                    .ToDictionary(payment => payment.Id);

                Assert.Equal(PaymentStatus.Completed, stored[unknownId].Status);
                Assert.Equal(PaymentStatus.Refunded, stored[failedWithHeldHoldId].Status);
                Assert.Equal(PaymentStatus.Failed, stored[failedWithReleasedHoldId].Status);
                Assert.Equal(PaymentStatus.Completed, stored[completedId].Status);
                Assert.Equal(PaymentStatus.Refunded, stored[refundedId].Status);
                Assert.Equal(PaymentStatus.Rejected, stored[rejectedId].Status);
            }
        }
        finally
        {
            await ExecuteAsync(
                adminBuilder.ConnectionString,
                $"DROP DATABASE IF EXISTS \"{databaseName}\" WITH (FORCE);");
        }
    }

    private static async Task SeedAccountAndWalletAsync(
        PayLinkDbContext db,
        Guid accountId,
        Guid walletId,
        DateTimeOffset createdAt)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO accounts ("Id", "CreatedAt", "Email", "FullName", "PasswordHash", "PhoneNumber", "Role", "Status", "VerificationLevel")
            VALUES ({accountId}, {createdAt}, {"migration@test.local"}, {"Migration Test"}, {"hash"}, {"+201000000001"}, {"Customer"}, {"Active"}, {"Basic"});
            """);

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO wallets ("Id", "AccountId", "Version")
            VALUES ({walletId}, {accountId}, {1});
            """);
    }

    private static async Task SeedPaymentAsync(
        PayLinkDbContext db,
        Guid paymentId,
        Guid accountId,
        Guid billerServiceId,
        string status,
        DateTimeOffset createdAt)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO payments ("Id", "AccountId", "AgentAccountId", "Amount", "BillerReference", "BillerServiceId", "CompletedAt", "CreatedAt", "FailureReason", "FeeAmount", "TotalAmount", "Status")
            VALUES ({paymentId}, {accountId}, {null}, {100m}, {null}, {billerServiceId}, {null}, {createdAt}, {null}, {0m}, {100m}, {status});
            """);
    }

    private static async Task SeedHoldAsync(
        PayLinkDbContext db,
        Guid walletId,
        Guid paymentId,
        string status,
        DateTimeOffset createdAt)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO holds ("Id", "Amount", "CreatedAt", "PaymentId", "ResolvedAt", "Status", "WalletId")
            VALUES ({Guid.NewGuid()}, {100m}, {createdAt}, {paymentId}, {null}, {status}, {walletId});
            """);
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private sealed class MigrationTestTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class MigrationTestCatalog(Guid serviceId) : IBillerCatalog
    {
        public Task<BillerServiceInfo?> FindServiceAsync(
            Guid billerServiceId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                billerServiceId == serviceId
                    ? new BillerServiceInfo(
                        serviceId,
                        "ELECTROCO",
                        "ELEC-1",
                        true,
                        Money.Of(5m),
                        Money.Of(10_000m))
                    : null);
    }

    private sealed class MigrationTestAdapterFactory(IBillerAdapter adapter) : IBillerAdapterFactory
    {
        public IBillerAdapter Create(string billerCode)
        {
            if (!string.Equals(billerCode, adapter.BillerCode, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"No adapter is registered for biller '{billerCode}'.");
            }

            return adapter;
        }
    }

    private sealed class MigrationTestAdapter : IBillerAdapter
    {
        private readonly Queue<BillerPaymentResult> _responses = new();
        private int _statusCalls;

        public string BillerCode => "ELECTROCO";
        public int StatusCalls => Volatile.Read(ref _statusCalls);

        public void QueueResponse(BillerPaymentStatus status, string? reason = null) =>
            _responses.Enqueue(new BillerPaymentResult(status, "REF-1", reason));

        public Task<BillInquiryResult> InquireAsync(
            BillInquiryRequest request,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<BillerPaymentResult> PayAsync(
            BillerPaymentRequest request,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<BillerPaymentResult> GetStatusAsync(
            string paymentReference,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _statusCalls);
            lock (_responses)
            {
                if (_responses.Count > 0)
                {
                    return Task.FromResult(_responses.Dequeue());
                }
            }

            return Task.FromResult(new BillerPaymentResult(BillerPaymentStatus.Unknown, null, "no response configured"));
        }
    }

    private sealed class MigrationTestWallet : IWalletOperations
    {
        private int _completeCalls;
        private int _releaseCalls;

        public int CompleteCalls => Volatile.Read(ref _completeCalls);
        public int ReleaseCalls => Volatile.Read(ref _releaseCalls);

        public Task<WalletBalances?> GetBalancesAsync(Guid walletId) =>
            throw new NotSupportedException();

        public Task<WalletResult> PlaceHoldAsync(Guid walletId, Guid paymentId, Money total) =>
            throw new NotSupportedException();

        public Task<WalletResult> ReleaseHoldAsync(Guid paymentId)
        {
            Interlocked.Increment(ref _releaseCalls);
            return Task.FromResult(WalletResult.Success());
        }

        public Task<WalletResult> CompleteHoldAsync(
            Guid paymentId,
            Money billAmount,
            Money fee,
            Money commission,
            Guid? agentId)
        {
            Interlocked.Increment(ref _completeCalls);
            return Task.FromResult(WalletResult.Success());
        }

        public Task<WalletResult> TopUpAsync(
            Guid topUpId,
            Guid walletId,
            Money amount,
            TopUpMethod method,
            Guid? agentId,
            string? reference) =>
            throw new NotSupportedException();
    }

    private sealed class MigrationTestFeeCalculation : IFeeCalculation
    {
        public Money CalculateFee(Guid billerServiceId, Money amount) => Money.Zero;

        public Money CalculateAgentCommission(Money fee) => fee * 0.4m;
    }

    private sealed class MigrationTestEventPublisher : IEventPublisher
    {
        private readonly List<object> _events = [];

        public IReadOnlyList<object> Events
        {
            get
            {
                lock (_events)
                {
                    return _events.ToList();
                }
            }
        }

        public Task PublishAsync<TEvent>(
            TEvent domainEvent,
            CancellationToken cancellationToken = default)
            where TEvent : class
        {
            lock (_events)
            {
                _events.Add(domainEvent);
            }

            return Task.CompletedTask;
        }
    }
}