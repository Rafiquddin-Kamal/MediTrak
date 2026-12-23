using MediTrack.Web.Services;

namespace MediTrack.Web.BackgroundServices;

/// <summary>F7: escalates unresolved patient decisions to administrators once their 24-hour deadline passes.</summary>
public sealed class DoctorLeaveEscalationWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<DoctorLeaveEscalationWorker> _logger;
    public DoctorLeaveEscalationWorker(IServiceScopeFactory scopeFactory, ILogger<DoctorLeaveEscalationWorker> logger)
    { _scopeFactory = scopeFactory; _logger = logger; }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<IDoctorLeaveService>();
                var count = await service.EscalateOverdueAsync(stoppingToken);
                if (count > 0) _logger.LogInformation("Escalated {Count} unresolved F7 leave cases.", count);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { _logger.LogError(ex, "F7 escalation sweep failed; it will retry on the next interval."); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
