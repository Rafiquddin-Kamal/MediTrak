using MediTrack.Web.Services;

namespace MediTrack.Web.BackgroundServices;

/// <summary>Passes lapsed F5 holds to the next patient every 30 seconds. The rules, including expiry, are in WaitlistService.</summary>
public sealed class WaitlistHoldWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<WaitlistHoldWorker> _logger;

    public WaitlistHoldWorker(IServiceScopeFactory scopeFactory, ILogger<WaitlistHoldWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        do
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<IWaitlistService>();
                var count = await service.ProcessHoldsAsync(stoppingToken);
                if (count > 0) _logger.LogInformation("Passed on or reopened {Count} waitlist slot(s).", count);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { _logger.LogError(ex, "F5 waitlist sweep failed; it will retry on the next interval."); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
