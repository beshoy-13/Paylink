using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using PayLink.Notifications;

namespace PayLink.Infrastructure.Notifications;

public sealed class NotificationRetryHostedService(
    IServiceScopeFactory scopeFactory,
    NotificationOptions options,
    ILogger<NotificationRetryHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.RetrySweepInterval);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var dispatch = scope.ServiceProvider.GetRequiredService<INotificationDispatch>();
                int retried = await dispatch.RetryDueAsync(stoppingToken);
                if (retried > 0)
                {
                    logger.LogInformation("Retried {NotificationCount} due notifications.", retried);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Failed to process due notification retries.");
            }
        }
    }
}
