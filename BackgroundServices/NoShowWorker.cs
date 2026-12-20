using MediTrack.Web.Services;

namespace MediTrack.Web.BackgroundServices;

/// <summary>Runs the F11 no-show sweep every minute. A scoped service is created for each pass.</summary>
public sealed class NoShowWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<NoShowWorker> _logger;
    public NoShowWorker(IServiceScopeFactory scopeFactory, ILogger<NoShowWorker> logger)
    { _scopeFactory = scopeFactory; _logger = logger; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<IVisitStatusService>();
                var count = await service.ProcessNoShowsAsync(stoppingToken);
                if (count > 0) _logger.LogInformation("Marked {Count} appointments as no-show.", count);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { _logger.LogError(ex, "F11 no-show sweep failed; it will retry on the next interval."); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
