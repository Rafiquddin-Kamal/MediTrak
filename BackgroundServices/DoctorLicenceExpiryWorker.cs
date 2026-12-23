using MediTrack.Web.Services;

namespace MediTrack.Web.BackgroundServices;

/// <summary>Checks approved doctor licences periodically; repository updates are conditional and idempotent.</summary>
public sealed class DoctorLicenceExpiryWorker(IServiceScopeFactory scopes, ILogger<DoctorLicenceExpiryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<IDoctorCredentialVerificationService>();
                var count = await service.ProcessExpiredLicencesAsync(stoppingToken);
                if (count > 0) logger.LogWarning("Automatically suspended {Count} doctor account(s) with expired licences.", count);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Doctor licence expiry processing failed; it will retry on the next cycle."); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
