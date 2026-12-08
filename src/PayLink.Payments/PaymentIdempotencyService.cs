using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace PayLink.Payments;

public sealed class PaymentIdempotencyService
{
    private readonly IPaymentIdempotencyStore _store;

    public PaymentIdempotencyService(IPaymentIdempotencyStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    public async Task<PaymentIdempotencyResult> ExecuteAsync(
        PaymentIdempotencyRequest request,
        Func<Payment, CancellationToken, Task> processNewPayment,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(processNewPayment);

        if (string.IsNullOrWhiteSpace(request.Key))
        {
            throw new ArgumentException("An idempotency key is required.", nameof(request));
        }

        if (request.Key.Length > 255)
        {
            throw new ArgumentException("An idempotency key cannot exceed 255 characters.", nameof(request));
        }

        var fingerprint = CreateFingerprint(request);
        var existing = await _store.FindAsync(request.AccountId, request.Key, cancellationToken);
        if (existing is not null)
        {
            return ExistingResult(existing, fingerprint);
        }

        var payment = new Payment(
            Guid.NewGuid(),
            request.AccountId,
            request.AgentAccountId,
            request.BillerServiceId,
            request.Amount,
            request.FeeAmount,
            request.TotalAmount,
            DateTimeOffset.UtcNow);
        var entry = new PaymentIdempotency(
            request.AccountId,
            request.Key,
            fingerprint,
            payment,
            payment.CreatedAt);

        if (!await _store.TryStartAsync(entry, cancellationToken))
        {
            existing = await _store.FindAsync(request.AccountId, request.Key, cancellationToken)
                ?? throw new InvalidOperationException(
                    "The idempotency store rejected a new key but no existing entry could be found.");

            return ExistingResult(existing, fingerprint);
        }

        // Do not rerun an uncertain side effect; retain InProgress for explicit handling.
        await processNewPayment(payment, cancellationToken);
        await _store.CompleteAsync(request.AccountId, request.Key, payment.Id, cancellationToken);

        return new PaymentIdempotencyResult(payment, PaymentIdempotencyStatus.Completed);
    }

    private static PaymentIdempotencyResult ExistingResult(
        PaymentIdempotency existing,
        string fingerprint)
    {
        if (!string.Equals(existing.RequestFingerprint, fingerprint, StringComparison.Ordinal))
        {
            throw new IdempotencyConflictException(existing.AccountId, existing.Key);
        }

        return new PaymentIdempotencyResult(existing.Payment, existing.Status);
    }

    private static string CreateFingerprint(PaymentIdempotencyRequest request)
    {
        var canonicalRequest = string.Join(
            '\n',
            request.AccountId.ToString("N"),
            request.AgentAccountId?.ToString("N") ?? string.Empty,
            request.BillerServiceId.ToString("N"),
            request.Amount.Amount.ToString("0.00", CultureInfo.InvariantCulture),
            request.FeeAmount.Amount.ToString("0.00", CultureInfo.InvariantCulture),
            request.TotalAmount.Amount.ToString("0.00", CultureInfo.InvariantCulture));

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest)));
    }
}