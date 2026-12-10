using PayLink.SharedKernel;
using PayLink.SharedKernel.Events;

namespace PayLink.Notifications.Tests;

// Acceptance criteria of US-28 (FR-22) and US-29 (FR-23), run through the event handler.
public class PaymentNotificationTests
{
    private static readonly Guid AccountId = Guid.Parse("c9188493-1a66-4f34-8838-57bb3d94b442");
    private static readonly Guid PaymentId = Guid.Parse("a16a8017-527a-4a63-b51a-23cb16998e54");
    private const string Phone = "+201000000000";
    private const string PushToken = "device-token-1";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryNotificationRepository _repository = new();
    private readonly ScriptedSender _sms = new(NotificationChannel.Sms);
    private readonly ScriptedSender _push = new(NotificationChannel.Push);
    private readonly NotificationService _service;
    private readonly PaymentNotificationHandler _handler;

    public PaymentNotificationTests()
    {
        _service = new NotificationService(
            _repository,
            new FixedRecipientDirectory(AccountId, new RecipientContact(Phone, PushToken)),
            [_sms, _push],
            _time,
            new NotificationOptions());
        _handler = new PaymentNotificationHandler(_service);
    }

    // US-28 "Completion": one SMS and one push with amount and reference.
    [Fact]
    public async Task Completed_SendsOneSmsAndOnePushWithAmountAndReference()
    {
        await _handler.HandleAsync(Completed());

        var sms = Assert.Single(_sms.Sent);
        var push = Assert.Single(_push.Sent);
        Assert.Equal(Phone, sms.Recipient);
        Assert.Equal(PushToken, push.Recipient);
        Assert.Contains("352.50 EGP", sms.Message);
        Assert.Contains("PL-1001", sms.Message);
        Assert.Equal(sms.Message, push.Message);

        var saved = await _repository.GetByPaymentAsync(PaymentId);
        Assert.Equal(2, saved.Count);
        Assert.All(saved, n => Assert.Equal(NotificationStatus.Delivered, n.Status));
    }

    // US-28 "Failure": SMS and push with a clear reason.
    [Fact]
    public async Task Refunded_SendsReasonAndReturnedAmount()
    {
        await _handler.HandleAsync(new PaymentRefunded(
            PaymentId, AccountId, "PL-1001", Money.Of(352.5m), "AquaCo refused the payment (code E42)",
            _time.GetUtcNow()));

        var sms = Assert.Single(_sms.Sent);
        Assert.Single(_push.Sent);
        Assert.Contains("AquaCo refused the payment (code E42)", sms.Message);
        Assert.Contains("352.50 EGP", sms.Message);
    }

    // US-28 "Failure (SMS provider down)": the push is still sent.
    [Fact]
    public async Task SmsProviderDown_PushIsStillDelivered()
    {
        _sms.AlwaysFail = true;

        await _handler.HandleAsync(Completed());

        Assert.Single(_push.Sent);
        var saved = await _repository.GetByPaymentAsync(PaymentId);
        Assert.Equal(NotificationStatus.Pending, saved.Single(n => n.Channel == NotificationChannel.Sms).Status);
        Assert.Equal(NotificationStatus.Delivered, saved.Single(n => n.Channel == NotificationChannel.Push).Status);
    }

    // US-28 "One per outcome": a duplicate success callback sends no second notification.
    [Fact]
    public async Task DuplicateCompletedEvent_SendsNoSecondNotification()
    {
        await _handler.HandleAsync(Completed());
        await _handler.HandleAsync(Completed());

        Assert.Single(_sms.Sent);
        Assert.Single(_push.Sent);
        Assert.Equal(2, (await _repository.GetByPaymentAsync(PaymentId)).Count);
    }

    // US-28 "Unknown": the customer is told it is being processed; no completion message yet.
    [Fact]
    public async Task Processing_TellsCustomerItIsBeingProcessed()
    {
        await _handler.HandleAsync(new PaymentProcessing(
            PaymentId, AccountId, "PL-1001", Money.Of(350m), _time.GetUtcNow()));

        var sms = Assert.Single(_sms.Sent);
        Assert.Contains("being processed", sms.Message);
        Assert.DoesNotContain("completed", sms.Message, StringComparison.OrdinalIgnoreCase);
    }

    // Unknown first, then Completed: both messages go out (different outcomes).
    [Fact]
    public async Task ProcessingThenCompleted_SendsBothMessages()
    {
        await _handler.HandleAsync(new PaymentProcessing(
            PaymentId, AccountId, "PL-1001", Money.Of(350m), _time.GetUtcNow()));
        await _handler.HandleAsync(Completed());

        Assert.Equal(2, _sms.Sent.Count);
        Assert.Equal(2, _push.Sent.Count);
    }

    // US-29 "Retry then success": first attempt and retry 1 fail, retry 2 succeeds.
    [Fact]
    public async Task RetryThenSuccess_DeliveredAndNoMoreAttempts()
    {
        _sms.FailNext(2);
        await _handler.HandleAsync(Completed());

        _time.Advance(TimeSpan.FromMinutes(1));
        await _service.RetryDueAsync();
        _time.Advance(TimeSpan.FromMinutes(1));
        await _service.RetryDueAsync();

        var sms = await SmsNotification();
        Assert.Equal(NotificationStatus.Delivered, sms.Status);
        Assert.Equal(3, sms.Attempts.Count);
        Assert.Equal(2, sms.RetryCount);

        _time.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(0, await _service.RetryDueAsync());
        Assert.Equal(3, _sms.Calls);
    }

    // US-29 "Exhaustion" through the service: 4 attempts, then Undelivered and no more tries.
    [Fact]
    public async Task AllRetriesFail_BecomesUndelivered()
    {
        _sms.AlwaysFail = true;
        await _handler.HandleAsync(Completed());

        for (var i = 0; i < 5; i++)
        {
            _time.Advance(TimeSpan.FromMinutes(1));
            await _service.RetryDueAsync();
        }

        var sms = await SmsNotification();
        Assert.Equal(NotificationStatus.Undelivered, sms.Status);
        Assert.Equal(4, _sms.Calls);
        Assert.All(sms.Attempts, attempt => Assert.Equal("Sms provider is down", attempt.Error));
    }

    [Fact]
    public async Task Retry_IsNotMadeBeforeTheIntervalHasPassed()
    {
        _sms.FailNext(1);
        await _handler.HandleAsync(Completed());

        _time.Advance(TimeSpan.FromSeconds(59));

        Assert.Equal(0, await _service.RetryDueAsync());
        Assert.Equal(1, _sms.Calls);
    }

    [Fact]
    public async Task CustomerWithoutPushToken_GetsSmsOnly()
    {
        var service = new NotificationService(
            _repository,
            new FixedRecipientDirectory(AccountId, new RecipientContact(Phone, PushToken: null)),
            [_sms, _push],
            _time,
            new NotificationOptions());

        await new PaymentNotificationHandler(service).HandleAsync(Completed());

        Assert.Single(_sms.Sent);
        Assert.Empty(_push.Sent);
    }

    private PaymentCompleted Completed() => new(
        PaymentId, AccountId, "PL-1001", Money.Of(350m), Money.Of(2.5m), Money.Of(352.5m), _time.GetUtcNow());

    private async Task<Notification> SmsNotification() =>
        (await _repository.GetByPaymentAsync(PaymentId)).Single(n => n.Channel == NotificationChannel.Sms);
}