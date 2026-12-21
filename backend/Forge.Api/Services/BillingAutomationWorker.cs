using Forge.Api.Infrastructure;

namespace Forge.Api.Services;

/// <summary>
/// Periodic billing automation: queues WhatsApp reminders, drains the outbox-like queue
/// stored in PostgreSQL, and reconciles pending online payments with the gateway.
/// </summary>
public sealed class BillingAutomationWorker(
    IServiceScopeFactory scopeFactory,
    AppOptions appOptions,
    ILogger<BillingAutomationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Clamp(appOptions.AutomationIntervalSeconds, 5, 3600));
        var reconcileInterval = TimeSpan.FromMinutes(Math.Clamp(appOptions.PaymentReconcileMinutes, 1, 1440));
        var lastReconcile = DateTimeOffset.MinValue;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var billing = scope.ServiceProvider.GetRequiredService<BillingService>();
                var whatsApp = scope.ServiceProvider.GetRequiredService<WhatsAppService>();

                if (DateTimeOffset.UtcNow - lastReconcile >= reconcileInterval)
                {
                    await billing.ReconcilePendingPaymentsAsync(stoppingToken);
                    lastReconcile = DateTimeOffset.UtcNow;
                }

                await whatsApp.EnqueueAutomaticRemindersAsync(stoppingToken);
                await whatsApp.ProcessQueueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Erro na automação financeira. A rotina tentará novamente no próximo ciclo.");
            }

            try
            {
                await Task.Delay(interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
