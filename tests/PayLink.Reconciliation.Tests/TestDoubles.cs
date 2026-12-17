using Microsoft.Extensions.Logging;

using PayLink.SharedKernel;

namespace PayLink.Reconciliation.Tests;

internal sealed class FakeTimeProvider(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

internal sealed class FakePaymentReconciliationPort : IPaymentReconciliationPort
{
    private readonly Dictionary<Guid, ReconcilablePayment> _payments = new();

    public List<Guid> ConfirmedPayments { get; } = [];
    public List<(Guid PaymentId, string Reason)> FailedAndRefundedPayments { get; } = [];

    public void Add(ReconcilablePayment payment) => _payments[payment.PaymentId] = payment;

    public ReconcilablePayment Get(Guid paymentId) => _payments[paymentId];

    public Task<IReadOnlyList<ReconcilablePayment>> GetPaymentsForReconciliationAsync(
        Guid billerId,
        DateOnly settlementDate,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ReconcilablePayment>>(_payments.Values.ToList());

    public Task ConfirmUnknownPaymentAsync(Guid paymentId, CancellationToken cancellationToken = default)
    {
        var payment = _payments[paymentId];
        if (payment.Status != ReconciliationPaymentStatus.Unknown)
        {
            throw new InvalidOperationException($"Expected Unknown payment, was {payment.Status}.");
        }

        _payments[paymentId] = payment with { Status = ReconciliationPaymentStatus.Completed };
        ConfirmedPayments.Add(paymentId);
        return Task.CompletedTask;
    }

    public Task FailAndRefundUnknownPaymentAsync(
        Guid paymentId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        var payment = _payments[paymentId];
        if (payment.Status != ReconciliationPaymentStatus.Unknown)
        {
            throw new InvalidOperationException($"Expected Unknown payment, was {payment.Status}.");
        }

        _payments[paymentId] = payment with { Status = ReconciliationPaymentStatus.Refunded };
        FailedAndRefundedPayments.Add((paymentId, reason));
        return Task.CompletedTask;
    }
}

internal sealed class RecordingLogger<T> : ILogger<T>
{
    public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter) =>
        Entries.Add((logLevel, formatter(state, exception), exception));
}