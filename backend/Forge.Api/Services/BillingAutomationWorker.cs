using Forge.Api.Infrastructure;

namespace Forge.Api.Services;

/// <summary>
/// Periodic billing automation: queues WhatsApp reminders with Pix QR codes and drains
/// the outbox-like queue stored in PostgreSQL.
/// </summary>
public sealed class BillingAutomationWorker(
    IServiceScopeFactory scopeFactory,
    AppOptions appOptions,
    ILogger<BillingAutomationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Clamp(appOptions.AutomationIntervalSeconds, 5, 3600));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var whatsApp = scope.ServiceProvider.GetRequiredService<WhatsAppService>();
                await whatsApp.EnqueueAutomaticRemindersAsync(stoppingToken);
                await whatsApp.ProcessQueueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Erro na automação de cobranças. A rotina tentará novamente no próximo ciclo.");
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
