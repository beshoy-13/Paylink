using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using PayLink.Accounts;
using PayLink.Fees;
using PayLink.Infrastructure;
using PayLink.Infrastructure.Fees;
using PayLink.Infrastructure.Persistence;
using PayLink.SharedKernel;
using PayLink.SharedKernel.Auditing;

namespace PayLink.Infrastructure.Tests;

[Collection("Postgres")]
public sealed class FeeConfigurationStoreTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly Guid Service =
        Guid.Parse("11111111-1111-1111-1111-111111111111");

    public async Task InitializeAsync()
    {
        await using PayLinkDbContext db = postgres.CreateDbContext();
        await db.Set<AuditEvent>()
            .Where(audit => audit.EntityId == Service)
            .ExecuteDeleteAsync();
        await db.Set<FeeConfiguration>()
            .Where(configuration => configuration.BillerServiceId == Service)
            .ExecuteDeleteAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Creates_a_persistent_fixed_fee_and_audit_event_with_actor_and_values()
    {
        Guid actorId = await SeedAdminAsync();
        using ServiceProvider provider = CreateProvider("2.50");

        FeeConfigurationUpdateResult result = await UpdateAsync(provider, 3.00m, actorId);

        Assert.True(result.Succeeded);
        Assert.Equal(2.50m, result.OldFee);
        Assert.Equal(3.00m, result.NewFee);

        await using PayLinkDbContext db = postgres.CreateDbContext();
        FeeConfiguration persisted = await db.Set<FeeConfiguration>()
            .SingleAsync(configuration => configuration.BillerServiceId == Service);
        Assert.Equal(Service, persisted.BillerServiceId);
        Assert.Equal(3.00m, persisted.FixedFee);
        Assert.Equal(persisted.CreatedAt, persisted.UpdatedAt);

        AuditEvent audit = await db.Set<AuditEvent>().SingleAsync(
            auditEvent => auditEvent.EntityId == Service && auditEvent.EventType == "FeeConfigurationChanged");
        Assert.Equal(actorId, audit.ActorAccountId);
        Assert.Equal("FeeConfigurationChanged", audit.EventType);
        Assert.Equal("FeeConfiguration", audit.EntityType);
        Assert.Equal(Service, audit.EntityId);

        using JsonDocument details = JsonDocument.Parse(audit.Details!);
        Assert.Equal(2.50m, details.RootElement.GetProperty("previous").GetProperty("fixedFee").GetDecimal());
        Assert.Equal(3.00m, details.RootElement.GetProperty("current").GetProperty("fixedFee").GetDecimal());
    }

    [Fact]
    public async Task Updates_existing_configuration_without_losing_creation_time()
    {
        using ServiceProvider provider = CreateProvider("2.50");
        await UpdateAsync(provider, 3.00m);

        DateTimeOffset createdAt;
        await using (PayLinkDbContext db = postgres.CreateDbContext())
            createdAt = (await db.Set<FeeConfiguration>()
                .SingleAsync(configuration => configuration.BillerServiceId == Service)).CreatedAt;

        FeeConfigurationUpdateResult result = await UpdateAsync(provider, 4.25m);

        Assert.True(result.Succeeded);
        Assert.Equal(3.00m, result.OldFee);
        Assert.Equal(4.25m, result.NewFee);

        await using PayLinkDbContext verifyDb = postgres.CreateDbContext();
        FeeConfiguration persisted = await verifyDb.Set<FeeConfiguration>().SingleAsync();
        Assert.Equal(4.25m, persisted.FixedFee);
        Assert.Equal(createdAt, persisted.CreatedAt);
        Assert.True(persisted.UpdatedAt >= persisted.CreatedAt);
        Assert.Equal(2, await verifyDb.Set<AuditEvent>()
            .CountAsync(auditEvent => auditEvent.EntityId == Service));
    }

    [Fact]
    public async Task Reloads_persisted_fee_after_a_new_service_provider_is_created()
    {
        using (ServiceProvider provider = CreateProvider("2.50"))
            await UpdateAsync(provider, 3.50m);

        using ServiceProvider restartedProvider = CreateProvider("2.50", registerFees: true);
        IFeeCalculation fees = restartedProvider.GetRequiredService<IFeeCalculation>();

        Money fee = fees.CalculateFee(Service, Money.Of(100m));
        Assert.Equal(Money.Of(3.50m), fee);
        Assert.Equal(Money.Of(1.40m), fees.CalculateAgentCommission(fee));
    }

    [Fact]
    public async Task Rejects_invalid_update_without_creating_configuration_or_audit()
    {
        using ServiceProvider provider = CreateProvider("2.50");

        FeeConfigurationUpdateResult result = await UpdateAsync(provider, -1m);

        Assert.False(result.Succeeded);
        await using PayLinkDbContext db = postgres.CreateDbContext();
        Assert.Empty(await db.Set<FeeConfiguration>()
            .Where(configuration => configuration.BillerServiceId == Service)
            .ToListAsync());
        Assert.Empty(await db.Set<AuditEvent>()
            .Where(auditEvent => auditEvent.EntityId == Service)
            .ToListAsync());
    }

    [Fact]
    public async Task Rolls_back_fee_change_when_audit_persistence_fails()
    {
        using ServiceProvider provider = CreateProvider("2.50");

        await Assert.ThrowsAsync<DbUpdateException>(
            () => UpdateAsync(provider, 3.00m, Guid.NewGuid()));

        await using PayLinkDbContext db = postgres.CreateDbContext();
        Assert.Empty(await db.Set<FeeConfiguration>()
            .Where(configuration => configuration.BillerServiceId == Service)
            .ToListAsync());
        Assert.Empty(await db.Set<AuditEvent>()
            .Where(auditEvent => auditEvent.EntityId == Service)
            .ToListAsync());
    }

    [Fact]
    public async Task Concurrent_updates_keep_fee_and_audit_records_consistent()
    {
        using ServiceProvider provider = CreateProvider("2.50");
        await UpdateAsync(provider, 3.00m);

        Task<FeeConfigurationUpdateResult> first = UpdateInNewScopeAsync(provider, 4.00m);
        Task<FeeConfigurationUpdateResult> second = UpdateInNewScopeAsync(provider, 5.00m);
        FeeConfigurationUpdateResult[] results = await Task.WhenAll(first, second);

        await using PayLinkDbContext db = postgres.CreateDbContext();
        FeeConfiguration persisted = await db.Set<FeeConfiguration>()
            .SingleAsync(configuration => configuration.BillerServiceId == Service);
        Assert.Contains(persisted.FixedFee, new[] { 4.00m, 5.00m });

        List<AuditEvent> events = await db.Set<AuditEvent>()
            .Where(auditEvent => auditEvent.EntityId == Service)
            .ToListAsync();
        Assert.Equal(1 + results.Count(result => result.Succeeded), events.Count);
        foreach (AuditEvent audit in events)
        {
            using JsonDocument details = JsonDocument.Parse(audit.Details!);
            decimal newFee = details.RootElement.GetProperty("current").GetProperty("fixedFee").GetDecimal();
            Assert.Contains(newFee, new[] { 3.00m, 4.00m, 5.00m });
        }
    }

    private async Task<Guid> SeedAdminAsync()
    {
        Account account = WalletBalanceTests.NewAccountWithWallet(AccountRole.Admin).Account;
        await using PayLinkDbContext db = postgres.CreateDbContext();
        db.Add(account);
        await db.SaveChangesAsync();
        return account.Id;
    }

    private async Task<FeeConfigurationUpdateResult> UpdateAsync(
        ServiceProvider provider,
        decimal fee,
        Guid? actorAccountId = null)
    {
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IFeeConfigurationStore store = scope.ServiceProvider.GetRequiredService<IFeeConfigurationStore>();
        return await store.UpdateFixedFeeAsync(Service, fee, actorAccountId);
    }

    private async Task<FeeConfigurationUpdateResult> UpdateInNewScopeAsync(
        ServiceProvider provider,
        decimal fee)
    {
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IFeeConfigurationStore store = scope.ServiceProvider.GetRequiredService<IFeeConfigurationStore>();
        return await store.UpdateFixedFeeAsync(Service, fee);
    }

    private ServiceProvider CreateProvider(string fee, bool registerFees = false)
    {
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:PayLink"] = postgres.ConnectionString,
                ["Fees:AgentCommissionRate"] = "0.40",
                [$"Fees:Services:{Service}:Type"] = "Fixed",
                [$"Fees:Services:{Service}:Fee"] = fee
            })
            .Build();

        IServiceCollection services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IConfiguration>(configuration)
            .AddInfrastructure(configuration);

        if (registerFees)
            services.AddFeesModule(configuration);

        return services.BuildServiceProvider();
    }
}