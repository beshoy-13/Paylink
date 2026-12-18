using Microsoft.Extensions.Logging;

namespace PayLink.BillerIntegration;

public sealed class BillerCallbackEvent
{
    public Guid Id { get; init; }
    public Guid BillerIntegrationId { get; init; }
    public string ExternalEventId { get; init; } = string.Empty;
    public string PaymentReference { get; init; } = string.Empty;
    public DateTimeOffset ReceivedAt { get; init; }
}

public sealed record BillerCallback(
    string BillerCode,
    string ExternalEventId,
    string PaymentReference,
    string? BillerReference,
    BillerPaymentStatus Status,
    string? Reason);

public sealed record TopUpNetCallbackSettings(Guid IntegrationId);

public enum BillerCallbackResult
{
    Applied,
    Duplicate
}

public interface IBillerCallbackStore
{
    Task<bool> TryRecordAsync(
        Guid billerIntegrationId,
        string externalEventId,
        string paymentReference,
        CancellationToken cancellationToken = default);

    Task ForgetAsync(
        Guid billerIntegrationId,
        string externalEventId,
        CancellationToken cancellationToken = default);
}

public interface IBillerCallbackSink
{
    Task ApplyAsync(BillerCallback callback, CancellationToken cancellationToken = default);
}

public sealed class BillerCallbackService(IBillerCallbackStore store, IBillerCallbackSink sink)
{
    public async Task<BillerCallbackResult> ProcessAsync(
        Guid billerIntegrationId,
        BillerCallback callback,
        CancellationToken cancellationToken = default)
    {
        bool firstTime = await store.TryRecordAsync(
            billerIntegrationId,
            callback.ExternalEventId,
            callback.PaymentReference,
            cancellationToken);

        if (!firstTime)
        {
            return BillerCallbackResult.Duplicate;
        }

        try
        {
            await sink.ApplyAsync(callback, cancellationToken);
        }
        catch
        {
            await store.ForgetAsync(billerIntegrationId, callback.ExternalEventId, CancellationToken.None);

            throw;
        }

        return BillerCallbackResult.Applied;
    }
}

public sealed class LoggingBillerCallbackSink(ILogger<LoggingBillerCallbackSink> logger) : IBillerCallbackSink
{
    public Task ApplyAsync(BillerCallback callback, CancellationToken cancellationToken = default)
    {
        logger.LogWarning(
            "No payment handler is registered for biller callbacks. BillerCode={BillerCode} PaymentReference={PaymentReference} Status={Status}",
            callback.BillerCode,
            callback.PaymentReference,
            callback.Status);

        return Task.CompletedTask;
    }
}