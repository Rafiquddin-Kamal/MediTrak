using MediTrack.Web.Services;

namespace MediTrack.Web.BackgroundServices;

/// <summary>Runs F14 every minute: reminders and automatic cancellation. The rules are in ReminderService.</summary>
public sealed class ReminderWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ReminderWorker> _logger;

    public ReminderWorker(IServiceScopeFactory scopeFactory, ILogger<ReminderWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var run = await scope.ServiceProvider.GetRequiredService<IReminderService>().ProcessAsync(stoppingToken);
                if (run.Sent + run.AutoCancelled > 0)
                    _logger.LogInformation("Sent {Sent} reminder(s) and cancelled {Cancelled} unconfirmed appointment(s).", run.Sent, run.AutoCancelled);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { _logger.LogError(ex, "F14 reminder pass failed; it will retry on the next interval."); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
