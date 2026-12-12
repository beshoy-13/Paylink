using System.Collections.Concurrent;

using PayLink.Accounts;
using PayLink.Payments;
using PayLink.SharedKernel;

namespace PayLink.Payments.Tests;

public class PaymentIdempotencyTests
{
    [Fact]
    public async Task ExecuteAsync_FirstRequestCreatesPaymentAndProcessesItOnce()
    {
        var store = new InMemoryPaymentIdempotencyStore();
        var service = new PaymentIdempotencyService(store);
        var processingCount = 0;

        var result = await service.ExecuteAsync(
            CreateRequest(),
            (payment, _) =>
            {
                Interlocked.Increment(ref processingCount);
                payment.TransitionTo(PaymentStatus.FundsHeld);
                return Task.CompletedTask;
            });

        Assert.Equal(PaymentIdempotencyStatus.Completed, result.Status);
        Assert.Equal(PaymentStatus.FundsHeld, result.Payment.Status);
        Assert.Equal(1, store.Count);
        Assert.Equal(1, processingCount);
    }

    [Fact]
    public async Task ExecuteAsync_DuplicateWithSamePayloadReturnsExistingPaymentWithoutProcessingAgain()
    {
        var store = new InMemoryPaymentIdempotencyStore();
        var service = new PaymentIdempotencyService(store);
        var processingCount = 0;
        var request = CreateRequest();

        var first = await service.ExecuteAsync(request, (_, _) =>
        {
            Interlocked.Increment(ref processingCount);
            return Task.CompletedTask;
        });
        var duplicate = await service.ExecuteAsync(request, (_, _) =>
        {
            Interlocked.Increment(ref processingCount);
            return Task.CompletedTask;
        });

        Assert.Equal(first.Payment.Id, duplicate.Payment.Id);
        Assert.Equal(PaymentIdempotencyStatus.Completed, duplicate.Status);
        Assert.Equal(1, store.Count);
        Assert.Equal(1, processingCount);
    }

    [Fact]
    public async Task ExecuteAsync_DuplicateWithDifferentPayloadThrowsConflict()
    {
        var store = new InMemoryPaymentIdempotencyStore();
        var service = new PaymentIdempotencyService(store);
        var processingCount = 0;

        await service.ExecuteAsync(CreateRequest(), (_, _) =>
        {
            Interlocked.Increment(ref processingCount);
            return Task.CompletedTask;
        });

        var exception = await Assert.ThrowsAsync<IdempotencyConflictException>(
            () => service.ExecuteAsync(CreateRequest(amount: 351m), (_, _) =>
            {
                Interlocked.Increment(ref processingCount);
                return Task.CompletedTask;
            }));

        Assert.Equal(CreateRequest().AccountId, exception.AccountId);
        Assert.Equal(CreateRequest().Key, exception.Key);
        Assert.Equal(1, store.Count);
        Assert.Equal(1, processingCount);
    }

    [Fact]
    public async Task ExecuteAsync_ChangesToPaymentDefiningFieldsConflict()
    {
        var original = CreateRequest();
        var changedRequests = new[]
        {
            original with { AgentAccountId = Guid.NewGuid() },
            original with { BillerServiceId = Guid.NewGuid() },
            original with { Amount = Money.Of(351m) },
            original with { FeeAmount = Money.Of(3m) },
            original with { TotalAmount = Money.Of(353.5m) }
        };

        foreach (var changedRequest in changedRequests)
        {
            var store = new InMemoryPaymentIdempotencyStore();
            var service = new PaymentIdempotencyService(store);

            await service.ExecuteAsync(original, (_, _) => Task.CompletedTask);

            await Assert.ThrowsAsync<IdempotencyConflictException>(
                () => service.ExecuteAsync(changedRequest, (_, _) => Task.CompletedTask));
            Assert.Equal(1, store.Count);
        }
    }

    [Fact]
    public async Task ExecuteAsync_MoneyValuesRoundedToTheSameTwoDecimalsMatchFingerprint()
    {
        var store = new InMemoryPaymentIdempotencyStore();
        var service = new PaymentIdempotencyService(store);
        var first = await service.ExecuteAsync(
            CreateRequest(),
            (_, _) => Task.CompletedTask);
        var duplicate = await service.ExecuteAsync(
            CreateRequest(amount: 350.004m),
            (_, _) => Task.CompletedTask);

        Assert.Equal(first.Payment.Id, duplicate.Payment.Id);
        Assert.Equal(1, store.Count);
    }

    [Fact]
    public async Task ExecuteAsync_DifferentAccountsCanUseSameKey()
    {
        var store = new InMemoryPaymentIdempotencyStore();
        var service = new PaymentIdempotencyService(store);
        var firstRequest = CreateRequest();
        var secondRequest = CreateRequest(accountId: Guid.NewGuid());

        var first = await service.ExecuteAsync(firstRequest, (_, _) => Task.CompletedTask);
        var second = await service.ExecuteAsync(secondRequest, (_, _) => Task.CompletedTask);

        Assert.NotEqual(first.Payment.Id, second.Payment.Id);
        Assert.Equal(2, store.Count);
    }

    [Fact]
    public async Task ExecuteAsync_ConcurrentDuplicatesCreateOnePaymentAndRequestOneHold()
    {
        const int concurrentRequests = 9;
        var store = new InMemoryPaymentIdempotencyStore(concurrentRequests);
        var service = new PaymentIdempotencyService(store);
        var request = CreateRequest();
        var wallet = new RecordingWalletOperations();
        var processingCount = 0;

        var results = await Task.WhenAll(
            Enumerable.Range(0, concurrentRequests).Select(_ => service.ExecuteAsync(
                request,
                async (payment, _) =>
                {
                    Interlocked.Increment(ref processingCount);
                    await wallet.PlaceHoldAsync(payment.AccountId, payment.Id, payment.TotalAmount);
                    payment.TransitionTo(PaymentStatus.FundsHeld);
                })));

        Assert.Equal(1, store.Count);
        Assert.Single(results.Select(result => result.Payment.Id).Distinct());
        Assert.Equal(1, processingCount);
        Assert.Single(wallet.Holds);
        Assert.Equal(results[0].Payment.Id, wallet.Holds.Single().PaymentId);
        Assert.All(results, result => Assert.Contains(
            result.Status,
            new[] { PaymentIdempotencyStatus.InProgress, PaymentIdempotencyStatus.Completed }));
    }

    [Fact]
    public async Task ExecuteAsync_RepeatedRequestWhileProcessingReturnsInProgress()
    {
        var store = new InMemoryPaymentIdempotencyStore();
        var service = new PaymentIdempotencyService(store);
        var processingStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var continueProcessing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var request = CreateRequest();

        var firstRequest = service.ExecuteAsync(request, async (_, cancellationToken) =>
        {
            processingStarted.SetResult();
            await continueProcessing.Task.WaitAsync(cancellationToken);
        });
        await processingStarted.Task;

        var duplicate = await service.ExecuteAsync(request, (_, _) => Task.CompletedTask);

        Assert.Equal(PaymentIdempotencyStatus.InProgress, duplicate.Status);
        continueProcessing.SetResult();
        Assert.Equal(PaymentIdempotencyStatus.Completed, (await firstRequest).Status);
    }

    [Fact]
    public async Task ExecuteAsync_ProcessingFailureLeavesRequestInProgress()
    {
        var store = new InMemoryPaymentIdempotencyStore();
        var service = new PaymentIdempotencyService(store);
        var request = CreateRequest();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.ExecuteAsync(request, (_, _) =>
                throw new InvalidOperationException("wallet operation failed")));

        var retry = await service.ExecuteAsync(request, (_, _) => Task.CompletedTask);

        Assert.Equal(PaymentIdempotencyStatus.InProgress, retry.Status);
        Assert.Equal(1, store.Count);
    }

    private static PaymentIdempotencyRequest CreateRequest(
        Guid? accountId = null,
        decimal amount = 350m) =>
        new(
            accountId ?? Guid.Parse("c9188493-1a66-4f34-8838-57bb3d94b442"),
            "request-123",
            null,
            Guid.Parse("15ce91fc-710a-46a1-a1ec-c72c33852fb1"),
            Money.Of(amount),
            Money.Of(2.5m),
            Money.Of(amount + 2.5m));

    private sealed class InMemoryPaymentIdempotencyStore : IPaymentIdempotencyStore
    {
        private readonly ConcurrentDictionary<(Guid AccountId, string Key), PaymentIdempotency> _entries = new();
        private readonly int _concurrentClaimants;
        private readonly TaskCompletionSource? _allClaimantsReady;
        private int _claimAttempts;

        public InMemoryPaymentIdempotencyStore(int concurrentClaimants = 0)
        {
            _concurrentClaimants = concurrentClaimants;
            if (concurrentClaimants > 0)
            {
                _allClaimantsReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        public int Count => _entries.Count;

        public Task<PaymentIdempotency?> FindAsync(
            Guid accountId,
            string key,
            CancellationToken cancellationToken = default)
        {
            _entries.TryGetValue((accountId, key), out var entry);
            return Task.FromResult(entry);
        }

        public async Task<bool> TryStartAsync(
            PaymentIdempotency entry,
            CancellationToken cancellationToken = default)
        {
            if (_allClaimantsReady is not null)
            {
                if (Interlocked.Increment(ref _claimAttempts) == _concurrentClaimants)
                {
                    _allClaimantsReady.SetResult();
                }

                await _allClaimantsReady.Task.WaitAsync(cancellationToken);
            }

            return _entries.TryAdd((entry.AccountId, entry.Key), entry);
        }

        public Task CompleteAsync(
            Guid accountId,
            string key,
            Guid paymentId,
            CancellationToken cancellationToken = default)
        {
            if (!_entries.TryGetValue((accountId, key), out var entry) ||
                entry.PaymentId != paymentId)
            {
                throw new InvalidOperationException("The idempotency entry does not match the payment.");
            }

            entry.MarkCompleted();
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingWalletOperations : IWalletOperations
    {
        private readonly ConcurrentBag<(Guid WalletId, Guid PaymentId, Money Total)> _holds = [];

        public IReadOnlyCollection<(Guid WalletId, Guid PaymentId, Money Total)> Holds => _holds.ToArray();

        public Task<WalletBalances?> GetBalancesAsync(Guid walletId) =>
            throw new NotSupportedException();

        public Task<WalletResult> PlaceHoldAsync(Guid walletId, Guid paymentId, Money total)
        {
            _holds.Add((walletId, paymentId, total));
            return Task.FromResult(WalletResult.Success());
        }

        public Task<WalletResult> ReleaseHoldAsync(Guid paymentId) =>
            throw new NotSupportedException();

        public Task<WalletResult> CompleteHoldAsync(
            Guid paymentId,
            Money billAmount,
            Money fee,
            Money commission,
            Guid? agentId) =>
            throw new NotSupportedException();

        public Task<WalletResult> TopUpAsync(
            Guid topUpId,
            Guid walletId,
            Money amount,
            TopUpMethod method,
            Guid? agentId,
            string? reference) =>
            throw new NotSupportedException();
    }
}