using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using PayLink.Infrastructure;
using PayLink.Infrastructure.Notifications;
using PayLink.Infrastructure.Repositories;
using PayLink.Notifications;
using PayLink.SharedKernel;

namespace PayLink.Infrastructure.Tests;

public sealed class NotificationRetryRegistrationTests
{
    [Fact]
    public async Task AddInfrastructure_BindsNotificationRetrySettings()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Notifications:MaxRetries"] = "5",
                ["Notifications:RetryInterval"] = "00:00:02",
                ["Notifications:RetrySweepInterval"] = "00:00:00.250",
                ["Notifications:SimulatePushTokens"] = "false"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(configuration);

        Assert.Contains(services, descriptor =>
            descriptor.ServiceType == typeof(INotificationRepository) &&
            descriptor.ImplementationType == typeof(EfNotificationRepository));
        Assert.Contains(services, descriptor =>
            descriptor.ServiceType == typeof(IRecipientDirectory) &&
            descriptor.ImplementationType == typeof(AccountRecipientDirectory));
        Assert.Contains(services, descriptor =>
            descriptor.ServiceType == typeof(INotificationDispatch) &&
            descriptor.ImplementationType == typeof(NotificationService));
        Assert.Contains(services, descriptor =>
            descriptor.ServiceType == typeof(PaymentNotificationHandler));
        Assert.Equal(2, services.Count(descriptor => descriptor.ServiceType == typeof(INotificationSender)));
        Assert.Equal(
            [NotificationChannel.Sms, NotificationChannel.Push],
            services
                .Where(descriptor => descriptor.ServiceType == typeof(INotificationSender))
                .Select(descriptor => ((INotificationSender)descriptor.ImplementationInstance!).Channel)
                .Order()
                .ToArray());

        var provider = services.BuildServiceProvider(validateScopes: true);
        try
        {
            var options = provider.GetRequiredService<NotificationOptions>();

            Assert.Equal(5, options.MaxRetries);
            Assert.Equal(TimeSpan.FromSeconds(2), options.RetryInterval);
            Assert.Equal(TimeSpan.FromMilliseconds(250), options.RetrySweepInterval);
            Assert.False(options.SimulatePushTokens);
            Assert.Contains(provider.GetServices<IHostedService>(), service =>
                service is NotificationRetryHostedService);
        }
        finally
        {
            await provider.DisposeAsync();
        }
    }

    [Fact]
    public async Task HostedRetryService_RetriesFailedSmsThreeTimesThenMarksItUndelivered()
    {
        Guid accountId = Guid.NewGuid();
        Guid paymentId = Guid.NewGuid();
        var repository = new InMemoryNotificationRepository();
        var sender = new AlwaysFailingSmsSender();
        var options = new NotificationOptions
        {
            MaxRetries = 3,
            RetryInterval = TimeSpan.FromMilliseconds(20),
            RetrySweepInterval = TimeSpan.FromMilliseconds(5)
        };

        using IHost host = new HostBuilder()
            .ConfigureServices(services =>
            {
                services.AddLogging();
                services.AddSingleton<INotificationRepository>(repository);
                services.AddSingleton<IRecipientDirectory>(new TestRecipientDirectory(accountId));
                services.AddSingleton<INotificationSender>(sender);
                services.AddSingleton(TimeProvider.System);
                services.AddSingleton(options);
                services.AddScoped<INotificationDispatch, NotificationService>();
                services.AddHostedService<NotificationRetryHostedService>();
            })
            .Build();

        await host.StartAsync();
        try
        {
            using var scope = host.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<INotificationDispatch>()
                .DispatchAsync(new NotificationRequest(
                    accountId,
                    paymentId,
                    NotificationTemplate.PaymentCompleted,
                    "Payment completed",
                    [NotificationChannel.Sms]));

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await sender.FourthAttempt.WaitAsync(timeout.Token);

            IReadOnlyList<Notification> notifications = [];
            while (!timeout.IsCancellationRequested)
            {
                notifications = await repository.GetByPaymentAsync(paymentId);
                if (notifications.Single().Status == NotificationStatus.Undelivered)
                {
                    break;
                }

                await Task.Delay(5, timeout.Token);
            }

            var notification = Assert.Single(notifications);
            Assert.Equal(NotificationStatus.Undelivered, notification.Status);
            Assert.Equal(4, notification.Attempts.Count);
            Assert.Equal(3, notification.RetryCount);
            Assert.Equal(4, sender.Calls);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    private sealed class TestRecipientDirectory(Guid accountId) : IRecipientDirectory
    {
        public Task<RecipientContact?> FindAsync(
            Guid requestedAccountId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(requestedAccountId == accountId
                ? new RecipientContact("+201000000000", null)
                : null);
    }

    private sealed class AlwaysFailingSmsSender : INotificationSender
    {
        private readonly TaskCompletionSource _fourthAttempt =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public NotificationChannel Channel => NotificationChannel.Sms;
        public int Calls { get; private set; }
        public Task FourthAttempt => _fourthAttempt.Task;

        public Task SendAsync(string recipient, string message, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (Calls == 4)
            {
                _fourthAttempt.TrySetResult();
            }

            throw new InvalidOperationException("SMS provider is down.");
        }
    }
}