using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using PayLink.Payments;

namespace PayLink.Infrastructure.Notifications;

/// <summary>
/// Periodic sweep for due Unknown-payment recovery work. The schedule and
/// ownership are stored in PostgreSQL, so a restart does not reset progress
/// and multiple instances can sweep safely.
/// </summary>
public sealed class PaymentRecoveryHostedService(
    IServiceScopeFactory scopeFactory,
    PaymentRecoveryOptions options,
    ILogger<PaymentRecoveryHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.SweepInterval);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var recovery = scope.ServiceProvider.GetRequiredService<PaymentRecoveryService>();
                int processed = await recovery.RecoverDuePaymentsAsync(stoppingToken);

                if (processed > 0)
                {
                    logger.LogInformation(
                        "Processed {PaymentCount} due payment recovery records.",
                        processed);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Failed to process due payment recovery work.");
            }
        }
    }
}