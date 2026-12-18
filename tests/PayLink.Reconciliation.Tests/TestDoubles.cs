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

    public void Add(ReconcilablePayment payment) => _payments[payment.PaymentId] = payment;

    public ReconcilablePayment Get(Guid paymentId) => _payments[paymentId];

    public bool TrySetStatus(Guid paymentId, ReconciliationPaymentStatus expectedStatus, ReconciliationPaymentStatus status)
    {
        if (!_payments.TryGetValue(paymentId, out ReconcilablePayment? payment)
            || payment.Status != expectedStatus)
        {
            return false;
        }

        _payments[paymentId] = payment with { Status = status };
        return true;
    }

    public Task<IReadOnlyList<ReconcilablePayment>> GetPaymentsForReconciliationAsync(
        Guid billerId,
        DateOnly settlementDate,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ReconcilablePayment>>(_payments.Values.ToList());
}

internal sealed class FakePaymentReconciliationStatePort(
    FakePaymentReconciliationPort payments) : IPaymentReconciliationStatePort
{
    public Task<bool> TryResolveUnknownPaymentAsync(
        Guid paymentId,
        Guid reconciliationRunId,
        ReconciliationPaymentStatus resolvedStatus,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(payments.TrySetStatus(
            paymentId, ReconciliationPaymentStatus.Unknown, resolvedStatus));
}

internal sealed class RecordingAuditLogger : PayLink.SharedKernel.Auditing.IAuditLogger
{
    public List<PayLink.SharedKernel.Auditing.AuditEvent> Events { get; } = [];

    public void Record(PayLink.SharedKernel.Auditing.AuditEvent auditEvent) =>
        Events.Add(auditEvent);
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