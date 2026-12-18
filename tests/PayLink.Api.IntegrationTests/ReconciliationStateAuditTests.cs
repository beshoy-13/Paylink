using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using PayLink.Accounts;
using PayLink.Api.Infrastructure;
using PayLink.Fees;
using PayLink.Infrastructure;
using PayLink.Infrastructure.Persistence;
using PayLink.Payments;
using PayLink.Reconciliation;
using PayLink.SharedKernel;
using PayLink.SharedKernel.Auditing;

namespace PayLink.Api.IntegrationTests;

[Collection("PaymentIntegration")]
public sealed class ReconciliationStateAuditTests(PaymentIntegrationFixture fixture)
{
    [Fact]
    public async Task UnknownPaymentResolution_AuditsCommittedStateTransitionOnce()
    {
        SeededCustomer customer = await fixture.SeedFundedCustomerWalletAsync(500m);
        Guid paymentId = Guid.NewGuid();
        Guid reconciliationRunId = Guid.NewGuid();
        var payment = new Payment(
            paymentId,
            customer.AccountId,
            null,
            Guid.NewGuid(),
            Money.Of(350m),
            Money.Zero,
            Money.Of(350m),
            DateTimeOffset.UtcNow,
            "AUDIT-STATE-1");
        payment.TransitionTo(PaymentStatus.FundsHeld);
        payment.TransitionTo(PaymentStatus.SentToBiller);
        payment.TransitionTo(PaymentStatus.Unknown);

        await using (var seedDb = fixture.CreateDbContext())
        {
            seedDb.Add(payment);
            await seedDb.SaveChangesAsync();
        }

        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:PayLink"] = fixture.ConnectionString,
                ["RabbitMq:Host"] = "localhost"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddInfrastructure(configuration);
        services.AddAccountsModule(configuration);
        services.AddSingleton<ICurrentActor>(new TestCurrentActor(customer.AccountId));
        services.AddSingleton<IBillerCatalog>(PaymentIntegrationFakes.CatalogFor(Guid.Empty));
        services.AddSingleton<IFeeCalculation>(PaymentIntegrationFakes.FixedFee(0));
        services.AddReconciliationModule();
        services.RemoveAll<IPaymentReconciliationPort>();
        services.AddScoped<IPaymentReconciliationPort, EmptyPaymentReconciliationPort>();

        await using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        Assert.Equal(
            "EfReconciliationRepository",
            scope.ServiceProvider.GetRequiredService<IReconciliationRepository>().GetType().Name);
        _ = scope.ServiceProvider.GetRequiredService<IReconciliation>();

        WalletResult hold = await scope.ServiceProvider.GetRequiredService<IWalletOperations>()
            .PlaceHoldAsync(customer.WalletId, paymentId, payment.TotalAmount);
        Assert.True(hold.Succeeded);

        IPaymentReconciliationStatePort statePort =
            scope.ServiceProvider.GetRequiredService<IPaymentReconciliationStatePort>();
        Assert.True(await statePort.TryResolveUnknownPaymentAsync(
            paymentId,
            reconciliationRunId,
            ReconciliationPaymentStatus.Completed));
        Assert.False(await statePort.TryResolveUnknownPaymentAsync(
            paymentId,
            reconciliationRunId,
            ReconciliationPaymentStatus.Failed));

        await using var verifyDb = fixture.CreateDbContext();
        Payment storedPayment = await verifyDb.Set<Payment>()
            .AsNoTracking()
            .SingleAsync(candidate => candidate.Id == paymentId);
        Assert.Equal(PaymentStatus.Completed, storedPayment.Status);

        AuditEvent auditEvent = await verifyDb.Set<AuditEvent>()
            .AsNoTracking()
            .SingleAsync(candidate =>
                candidate.EntityId == paymentId && candidate.EventType == "PaymentStatusChanged");
        Assert.Equal("PaymentStatusChanged", auditEvent.EventType);
        Assert.Equal("Payment", auditEvent.EntityType);
        Assert.Null(auditEvent.ActorAccountId);
        Assert.NotEqual(default, auditEvent.CreatedAt);

        using JsonDocument details = JsonDocument.Parse(auditEvent.Details!);
        Assert.Equal(
            reconciliationRunId,
            details.RootElement.GetProperty("reconciliationRunId").GetGuid());
        Assert.Equal(
            PaymentStatus.Unknown.ToString(),
            details.RootElement.GetProperty("previousStatus").GetString());
        Assert.Equal(
            PaymentStatus.Completed.ToString(),
            details.RootElement.GetProperty("resultingStatus").GetString());
    }

    private sealed class EmptyPaymentReconciliationPort : IPaymentReconciliationPort
    {
        public Task<IReadOnlyList<ReconcilablePayment>> GetPaymentsForReconciliationAsync(
            Guid billerId,
            DateOnly settlementDate,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ReconcilablePayment>>([]);
    }

    private sealed record TestCurrentActor(Guid? ActorAccountId) : ICurrentActor;
}