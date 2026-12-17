using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using PayLink.Accounts;
using PayLink.BillerIntegration;
using PayLink.Fees;
using PayLink.Infrastructure;
using PayLink.Infrastructure.Persistence;
using PayLink.Payments;
using PayLink.SharedKernel;

using Testcontainers.PostgreSql;

namespace PayLink.Api.IntegrationTests;

public sealed class PaymentIntegrationFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container =
        new PostgreSqlBuilder("postgres:17").Build();

    public string ConnectionString => _container.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        await using var db = CreateDbContext();
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    public PayLinkDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<PayLinkDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        return new PayLinkDbContext(options);
    }

    /// <summary>
    /// Builds a provider with real PostgreSQL persistence + real Accounts/Wallet services.
    /// Unfinished dependencies default to explicit fakes (catalog/fraud/wallet locator/biller adapter/fee calc).
    /// Switch methods allow replacing a fake with a real registration later without changing test scenarios.
    /// </summary>
    public ServiceProvider CreateProvider(Action<PaymentIntegrationOptions>? configure = null)
    {
        var options = new PaymentIntegrationOptions();
        configure?.Invoke(options);
        options.Validate();

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:PayLink"] = ConnectionString,
                ["RabbitMq:Host"] = "localhost",
                ["RabbitMq:Port"] = "5672",
                ["RabbitMq:VirtualHost"] = "/",
                ["RabbitMq:Username"] = "guest",
                ["RabbitMq:Password"] = "guest"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging(b => b.ClearProviders());
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));

        // Real infrastructure (DbContext, EF stores, wallet repo, outbox/messaging wiring, etc.)
        services.AddInfrastructure(configuration);
        // Real Accounts module (IWalletOperations -> WalletService)
        services.AddAccountsModule(configuration);

        // Payment orchestration components (real). These are not wired by API yet (PR 3).
        services.AddScoped<PaymentIdempotencyService>();
        services.AddScoped<PaymentOrchestrator>();
        services.AddSingleton(new PaymentProcessingOptions
        {
            BillerTimeout = options.BillerTimeout
        });

        // Explicit dependency selection. Defaults are fake for unfinished dependencies.
        options.ApplyCatalog(services);
        options.ApplyFraudAssessment(services);
        options.ApplyWalletLocator(services);
        options.ApplyBillerAdapterFactory(services);
        options.ApplyFeeCalculation(services);

        // Ensure selected real registrations are actually present.
        EnsureRequiredServices(services, options);

        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = false
        });
    }

    private static void EnsureRequiredServices(IServiceCollection services, PaymentIntegrationOptions options)
    {
        // Real selections must have been registered by Apply* methods; fail fast with clear errors.
        if (options.CatalogMode == DependencyMode.Real && !services.Any(d => d.ServiceType == typeof(IBillerCatalog)))
            throw new InvalidOperationException("Real catalog was selected but no IBillerCatalog registration was provided.");
        if (options.FraudMode == DependencyMode.Real && !services.Any(d => d.ServiceType == typeof(IFraudAssessment)))
            throw new InvalidOperationException("Real fraud assessment was selected but no IFraudAssessment registration was provided.");
        if (options.WalletLocatorMode == DependencyMode.Real && !services.Any(d => d.ServiceType == typeof(IWalletLocator)))
            throw new InvalidOperationException("Real wallet locator was selected but no IWalletLocator registration was provided.");
        if (options.BillerAdapterFactoryMode == DependencyMode.Real && !services.Any(d => d.ServiceType == typeof(IBillerAdapterFactory)))
            throw new InvalidOperationException("Real biller adapter factory was selected but no IBillerAdapterFactory registration was provided.");
        if (options.FeeCalculationMode == DependencyMode.Real && !services.Any(d => d.ServiceType == typeof(IFeeCalculation)))
            throw new InvalidOperationException("Real fee calculation was selected but no IFeeCalculation registration was provided.");
    }

    public async Task<SeededCustomer> SeedFundedCustomerWalletAsync(decimal amount)
    {
        await using var db = CreateDbContext();

        var accountId = Guid.NewGuid();
        var walletId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var email = $"{accountId:N}@test.paylink.local";
        var phone = accountId.ToString("N")[..12];
        var amountValue = Money.Of(amount).Amount;

        // Seed using real schema (accounts/wallets/ledger_entries). This uses the existing domain tables
        // and constraints; it does not bypass wallet logic or fake balances.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO accounts ("Id", "FullName", "Email", "PhoneNumber", "PasswordHash", "Role", "VerificationLevel", "Status", "CreatedAt")
            VALUES ({accountId}, {"Integration Test User"}, {email}, {phone}, {"test-password-hash"}, {"Customer"}, {"Basic"}, {"Active"}, {now});
            """);

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO wallets ("Id", "AccountId", "Version")
            VALUES ({walletId}, {accountId}, {0});
            """);

        // TopUpId stays NULL: the opening credit is fixture data, not a real TopUp
        // aggregate. The newer schema has an FK from ledger_entries.TopUpId to
        // topups(Id), and balance calculation does not depend on that column.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO ledger_entries ("Id", "WalletId", "TopUpId", "PaymentId", "RefundRequestId", "Amount", "EntryType", "Description", "CreatedAt")
            VALUES ({Guid.NewGuid()}, {walletId}, {null}, {null}, {null}, {amountValue}, {"TopUp"}, {"Integration test opening credit"}, {now});
            """);

        return new SeededCustomer(accountId, walletId);
    }

    public async Task SeedSystemWalletAsync()
    {
        // System wallet/account is seeded by migration. This helper only verifies presence.
        await using var db = CreateDbContext();
        var exists = await db.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*)::int AS "Value"
            FROM wallets
            WHERE "Id" = '00000000-0000-0000-0000-000000000002'
            """).SingleAsync();

        if (exists != 1)
            throw new InvalidOperationException("Expected seeded system wallet '00000000-0000-0000-0000-000000000002' to exist after migrations.");
    }
}

public sealed record SeededCustomer(Guid AccountId, Guid WalletId);

public enum DependencyMode
{
    Fake,
    Real
}

public sealed class PaymentIntegrationOptions
{
    // Defaults for PR 1: real DB/wallet/persistence, fake unfinished dependencies.
    public DependencyMode CatalogMode { get; private set; } = DependencyMode.Fake;
    public DependencyMode FraudMode { get; private set; } = DependencyMode.Fake;
    public DependencyMode WalletLocatorMode { get; private set; } = DependencyMode.Fake;
    public DependencyMode BillerAdapterFactoryMode { get; private set; } = DependencyMode.Fake;
    public DependencyMode FeeCalculationMode { get; private set; } = DependencyMode.Fake;

    public TimeSpan BillerTimeout { get; set; } = TimeSpan.FromSeconds(10);

    public IBillerCatalog? CatalogFake { get; private set; }
    public IFraudAssessment? FraudFake { get; private set; }
    public IWalletLocator? WalletLocatorFake { get; private set; }
    public IBillerAdapterFactory? BillerAdapterFactoryFake { get; private set; }
    public IFeeCalculation? FeeCalculationFake { get; private set; }

    public Action<IServiceCollection>? RegisterRealCatalog { get; private set; }
    public Action<IServiceCollection>? RegisterRealFraudAssessment { get; private set; }
    public Action<IServiceCollection>? RegisterRealWalletLocator { get; private set; }
    public Action<IServiceCollection>? RegisterRealBillerAdapterFactory { get; private set; }
    public Action<IServiceCollection>? RegisterRealFeeCalculation { get; private set; }

    public void UseFakeCatalog(IBillerCatalog fake)
    {
        CatalogMode = DependencyMode.Fake;
        CatalogFake = fake ?? throw new ArgumentNullException(nameof(fake));
    }

    public void UseRealCatalog(Action<IServiceCollection> register)
    {
        CatalogMode = DependencyMode.Real;
        RegisterRealCatalog = register ?? throw new ArgumentNullException(nameof(register));
    }

    public void UseFakeFraudAssessment(IFraudAssessment fake)
    {
        FraudMode = DependencyMode.Fake;
        FraudFake = fake ?? throw new ArgumentNullException(nameof(fake));
    }

    public void UseRealFraudAssessment(Action<IServiceCollection> register)
    {
        FraudMode = DependencyMode.Real;
        RegisterRealFraudAssessment = register ?? throw new ArgumentNullException(nameof(register));
    }

    public void UseFakeWalletLocator(IWalletLocator fake)
    {
        WalletLocatorMode = DependencyMode.Fake;
        WalletLocatorFake = fake ?? throw new ArgumentNullException(nameof(fake));
    }

    public void UseRealWalletLocator(Action<IServiceCollection> register)
    {
        WalletLocatorMode = DependencyMode.Real;
        RegisterRealWalletLocator = register ?? throw new ArgumentNullException(nameof(register));
    }

    public void UseFakeBillerAdapterFactory(IBillerAdapterFactory fake)
    {
        BillerAdapterFactoryMode = DependencyMode.Fake;
        BillerAdapterFactoryFake = fake ?? throw new ArgumentNullException(nameof(fake));
    }

    public void UseRealBillerAdapterFactory(Action<IServiceCollection> register)
    {
        BillerAdapterFactoryMode = DependencyMode.Real;
        RegisterRealBillerAdapterFactory = register ?? throw new ArgumentNullException(nameof(register));
    }

    public void UseFakeFeeCalculation(IFeeCalculation fake)
    {
        FeeCalculationMode = DependencyMode.Fake;
        FeeCalculationFake = fake ?? throw new ArgumentNullException(nameof(fake));
    }

    public void UseRealFeeCalculation(Action<IServiceCollection> register)
    {
        FeeCalculationMode = DependencyMode.Real;
        RegisterRealFeeCalculation = register ?? throw new ArgumentNullException(nameof(register));
    }

    public void Validate()
    {
        if (CatalogMode == DependencyMode.Fake && CatalogFake is null)
            throw new InvalidOperationException("Fake catalog mode selected but no fake IBillerCatalog was configured.");
        if (FraudMode == DependencyMode.Fake && FraudFake is null)
            throw new InvalidOperationException("Fake fraud mode selected but no fake IFraudAssessment was configured.");
        if (WalletLocatorMode == DependencyMode.Fake && WalletLocatorFake is null)
            throw new InvalidOperationException("Fake wallet locator mode selected but no fake IWalletLocator was configured.");
        if (BillerAdapterFactoryMode == DependencyMode.Fake && BillerAdapterFactoryFake is null)
            throw new InvalidOperationException("Fake biller adapter factory mode selected but no fake IBillerAdapterFactory was configured.");
        if (FeeCalculationMode == DependencyMode.Fake && FeeCalculationFake is null)
            throw new InvalidOperationException("Fake fee calculation mode selected but no fake IFeeCalculation was configured.");
    }

    public void ApplyCatalog(IServiceCollection services)
    {
        if (CatalogMode == DependencyMode.Real)
        {
            RegisterRealCatalog!(services);
            return;
        }

        services.RemoveAll<IBillerCatalog>();
        services.AddSingleton(CatalogFake!);
    }

    public void ApplyFraudAssessment(IServiceCollection services)
    {
        if (FraudMode == DependencyMode.Real)
        {
            RegisterRealFraudAssessment!(services);
            return;
        }

        services.RemoveAll<IFraudAssessment>();
        services.AddSingleton(FraudFake!);
    }

    public void ApplyWalletLocator(IServiceCollection services)
    {
        if (WalletLocatorMode == DependencyMode.Real)
        {
            RegisterRealWalletLocator!(services);
            return;
        }

        services.RemoveAll<IWalletLocator>();
        services.AddSingleton(WalletLocatorFake!);
    }

    public void ApplyBillerAdapterFactory(IServiceCollection services)
    {
        if (BillerAdapterFactoryMode == DependencyMode.Real)
        {
            RegisterRealBillerAdapterFactory!(services);
            return;
        }

        services.RemoveAll<IBillerAdapterFactory>();
        services.AddSingleton(BillerAdapterFactoryFake!);
    }

    public void ApplyFeeCalculation(IServiceCollection services)
    {
        if (FeeCalculationMode == DependencyMode.Real)
        {
            RegisterRealFeeCalculation!(services);
            return;
        }

        services.RemoveAll<IFeeCalculation>();
        services.AddSingleton(FeeCalculationFake!);
    }
}