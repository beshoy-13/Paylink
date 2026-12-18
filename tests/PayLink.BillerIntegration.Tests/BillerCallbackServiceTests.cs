namespace PayLink.BillerIntegration.Tests;

public class BillerCallbackServiceTests
{
    private static readonly Guid Integration = Guid.Parse("e0000000-0000-0000-0000-000000000003");

    [Fact]
    public async Task ProcessAsync_FirstCallback_IsApplied()
    {
        FakeSink sink = new();
        BillerCallbackService service = new(new FakeStore(), sink);

        BillerCallbackResult result = await service.ProcessAsync(Integration, Callback("EVT-1"));

        Assert.Equal(BillerCallbackResult.Applied, result);
        Assert.Equal(1, sink.Applied);
    }

    [Fact]
    public async Task ProcessAsync_DuplicateCallback_IsIgnored()
    {
        FakeSink sink = new();
        BillerCallbackService service = new(new FakeStore(), sink);

        await service.ProcessAsync(Integration, Callback("EVT-1"));
        BillerCallbackResult second = await service.ProcessAsync(Integration, Callback("EVT-1"));

        Assert.Equal(BillerCallbackResult.Duplicate, second);
        Assert.Equal(1, sink.Applied);
    }

    [Fact]
    public async Task ProcessAsync_SameEventIdForAnotherIntegration_IsApplied()
    {
        FakeSink sink = new();
        BillerCallbackService service = new(new FakeStore(), sink);

        await service.ProcessAsync(Integration, Callback("EVT-1"));
        BillerCallbackResult other = await service.ProcessAsync(Guid.NewGuid(), Callback("EVT-1"));

        Assert.Equal(BillerCallbackResult.Applied, other);
        Assert.Equal(2, sink.Applied);
    }

    [Fact]
    public async Task ProcessAsync_SimultaneousDuplicates_AreAppliedOnce()
    {
        FakeSink sink = new();
        BillerCallbackService service = new(new FakeStore(), sink);

        BillerCallbackResult[] results = await Task.WhenAll(
            service.ProcessAsync(Integration, Callback("EVT-1")),
            service.ProcessAsync(Integration, Callback("EVT-1")));

        Assert.Equal(1, results.Count(r => r == BillerCallbackResult.Applied));
        Assert.Equal(1, sink.Applied);
    }

    [Fact]
    public async Task ProcessAsync_SinkFails_AllowsTheRetryToBeApplied()
    {
        FakeSink sink = new() { FailNext = true };
        BillerCallbackService service = new(new FakeStore(), sink);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ProcessAsync(Integration, Callback("EVT-1")));
        BillerCallbackResult retry = await service.ProcessAsync(Integration, Callback("EVT-1"));

        Assert.Equal(BillerCallbackResult.Applied, retry);
        Assert.Equal(1, sink.Applied);
    }

    private static BillerCallback Callback(string eventId) =>
        new("TOPUPNET", eventId, "PAY-1", "TU-1", BillerPaymentStatus.Succeeded, null);

    private sealed class FakeStore : IBillerCallbackStore
    {
        private readonly HashSet<(Guid, string)> _seen = [];

        public Task<bool> TryRecordAsync(
            Guid billerIntegrationId,
            string externalEventId,
            string paymentReference,
            CancellationToken cancellationToken = default)
        {
            lock (_seen)
            {
                return Task.FromResult(_seen.Add((billerIntegrationId, externalEventId)));
            }
        }

        public Task ForgetAsync(
            Guid billerIntegrationId,
            string externalEventId,
            CancellationToken cancellationToken = default)
        {
            lock (_seen)
            {
                _seen.Remove((billerIntegrationId, externalEventId));
            }

            return Task.CompletedTask;
        }
    }

    private sealed class FakeSink : IBillerCallbackSink
    {
        private int _applied;

        public int Applied => _applied;

        public bool FailNext { get; set; }

        public Task ApplyAsync(BillerCallback callback, CancellationToken cancellationToken = default)
        {
            if (FailNext)
            {
                FailNext = false;

                throw new InvalidOperationException();
            }

            Interlocked.Increment(ref _applied);

            return Task.CompletedTask;
        }
    }
}