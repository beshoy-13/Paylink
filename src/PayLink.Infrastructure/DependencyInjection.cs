using MassTransit;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

using PayLink.Accounts;
using PayLink.BillerIntegration;
using PayLink.Fees;
using PayLink.Fraud;
using PayLink.Infrastructure.Bootstrap;
using PayLink.Infrastructure.Events;
using PayLink.Infrastructure.Fees;
using PayLink.Infrastructure.Notifications;
using PayLink.Infrastructure.Persistence;
using PayLink.Infrastructure.Repositories;
using PayLink.Notifications;
using PayLink.Payments;
using PayLink.Reconciliation;
using PayLink.SharedKernel.Auditing;
using PayLink.SharedKernel.Events;


namespace PayLink.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.TryAddSingleton(TimeProvider.System);
        var connectionString =
            configuration.GetConnectionString("PayLink");

        services.AddDbContextFactory<PayLinkDbContext>(options =>
        {
            options.UseNpgsql(connectionString);
        });
        services.AddScoped<AdminAccountSeeder>();

        // each request gets its own database connection
        services.AddScoped<IAccountRepository, EfAccountRepository>();
        services.AddScoped<IWalletRepository, WalletRepository>();
        services.AddWalletApiServices();
        services.AddScoped<IPaymentIdempotencyStore, EfPaymentIdempotencyStore>();
        services.AddScoped<EfPaymentStore>();
        services.AddScoped<IPaymentStore>(sp => sp.GetRequiredService<EfPaymentStore>());
        services.AddScoped<IPaymentQuery>(sp => sp.GetRequiredService<EfPaymentStore>());
        services.AddScoped<IPaymentRecoveryStore>(sp => sp.GetRequiredService<EfPaymentStore>());
        services.AddScoped<IWalletLocator, EfWalletLocator>();

        services.AddScoped<IFraudActivityStore, EfFraudActivityStore>();
        services.AddSingleton<CairoDayCalculator>();
        services.AddScoped<IFraudStatusQuery, FraudStatusQuery>();
        services.AddScoped<IFeeConfigurationStore, ConfiguredFeeConfigurationStore>();
        services.AddSingleton<PaymentLimitOptions>(provider =>
        {
            var section = configuration.GetSection("Limits");
            return new PaymentLimitOptions
            {
                BasicDailyLimit = section.GetValue("BasicDailyLimit", 5_000m),
                VerifiedDailyLimit = section.GetValue("VerifiedDailyLimit", 30_000m),
                MinimumSinglePayment = section.GetValue("MinimumSinglePayment", 5m),
                MaximumSinglePayment = section.GetValue("MaximumSinglePayment", 10_000m)
            };
        });
        services.AddSingleton<FraudRuntimeState>();
        services.AddScoped<IFraudAssessment, FraudAssessment>();
        services.AddSingleton<IPaymentLimitConfigurationStore>(
            provider => new PaymentLimitConfigurationStore(
                provider.GetRequiredService<PaymentLimitOptions>()));
        services.AddScoped<IEventPublisher, MassTransitEventPublisher>();
        services.TryAddSingleton<IBillerAdapterFactory>(
            sp => new BillerAdapterFactory(sp.GetServices<IBillerAdapter>()));

        var processingOptions =
            configuration.GetSection("Payments:Processing").Get<PaymentProcessingOptions>() ??
            new PaymentProcessingOptions();
        var recoveryOptions =
            configuration.GetSection("Payments:Recovery").Get<PaymentRecoveryOptions>() ??
            new PaymentRecoveryOptions();

        // Fail clearly during application startup, not on the first recovery sweep.
        recoveryOptions.Validate(processingOptions);

        services.TryAddSingleton(processingOptions);
        services.AddSingleton(recoveryOptions);
        services.AddScoped<PaymentRecoveryService>();
        services.AddHostedService<PaymentRecoveryHostedService>();

        // Keep retry and deduplication state durable across processes and restarts.
        services.AddScoped<INotificationRepository, EfNotificationRepository>();
        services.AddSingleton<INotificationSender>(
            new SimulatedNotificationSender(NotificationChannel.Sms));
        services.AddSingleton<INotificationSender>(
            new SimulatedNotificationSender(NotificationChannel.Push));
        var notificationOptions =
            configuration.GetSection("Notifications").Get<NotificationOptions>() ?? new NotificationOptions();
        services.AddSingleton(notificationOptions);
        services.AddScoped<IRecipientDirectory, AccountRecipientDirectory>();
        services.AddScoped<INotificationDispatch, NotificationService>();
        services.AddScoped<PaymentNotificationHandler>();
        services.AddHostedService<NotificationRetryHostedService>();

        var rabbitMq = configuration.GetSection("RabbitMq");
        services.AddMassTransit(bus =>
        {
            bus.AddConsumer<PaymentProcessingConsumer>();
            bus.AddConsumer<PaymentCompletedConsumer>();
            bus.AddConsumer<PaymentRefundedConsumer>();
            bus.AddConsumer<PaymentFailedConsumer>();

            bus.AddEntityFrameworkOutbox<PayLinkDbContext>(outbox =>
            {
                outbox.UsePostgres();
                // Bus outbox delivery retry configuration (ConfigureDeliveryRetry) is a MassTransit 9 API.
                // On MassTransit 8 the delivery service retries failed outbox deliveries on subsequent sweeps.
                outbox.UseBusOutbox();
            });

            bus.AddConfigureEndpointsCallback((context, _, endpoint) =>
            {
                endpoint.UseMessageRetry(retry =>
                    retry.Exponential(
                        retryLimit: 3,
                        minInterval: TimeSpan.FromSeconds(1),
                        maxInterval: TimeSpan.FromSeconds(30),
                        intervalDelta: TimeSpan.FromSeconds(5)));
                endpoint.UseEntityFrameworkOutbox<PayLinkDbContext>(context);
            });

            bus.UsingRabbitMq((context, cfg) =>
            {
                cfg.Host(
                    rabbitMq["Host"] ?? "localhost",
                    rabbitMq.GetValue<ushort?>("Port") ?? 5672,
                    rabbitMq["VirtualHost"] ?? "/",
                    host =>
                    {
                        host.Username(rabbitMq["Username"] ?? "guest");
                        host.Password(rabbitMq["Password"] ?? "guest");
                    });
                cfg.ConfigureEndpoints(context);
            });
        });

        // Fees
        services.TryAddSingleton(TimeProvider.System);

        services.TryAddSingleton(
            TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo"));

        bool hasPayLinkConnectionString = !string.IsNullOrWhiteSpace(connectionString);
        services.AddSingleton(sp =>
            new ConfiguredFeeStrategyResolver(
                configuration.GetSection("Fees:Services"),
                sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<TimeZoneInfo>(),
                sp.GetRequiredService<ILogger<ConfiguredFeeStrategyResolver>>(),
                hasPayLinkConnectionString
                    ? sp.GetRequiredService<IDbContextFactory<PayLinkDbContext>>()
                    : null));
        services.AddSingleton<IFeeStrategyResolver>(
            sp => sp.GetRequiredService<ConfiguredFeeStrategyResolver>());

        // Audit Event
        services.AddScoped<IAuditLogger, EfAuditLogger>();



        // for reconciliation
        services.AddScoped<IReconciliationRepository, EfReconciliationRepository>();
        services.AddScoped<IPaymentReconciliationPort, EfPaymentReconciliationPort>();
        return services;
    }
}