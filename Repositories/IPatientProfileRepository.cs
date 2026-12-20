using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

/// <summary>Patient profile IDs are the corresponding users._id values used by F8.</summary>
public interface IPatientProfileRepository
{
    Task<PatientProfile?> GetByUserIdAsync(string userId);
    Task CreateAsync(PatientProfile profile);
    Task ReplaceAsync(PatientProfile profile);

    /// <summary>Atomically records a no-show/late-cancellation strike and applies the rolling 30-day, 3-strike, 7-day block.</summary>
    Task<DateTime?> RegisterBookingStrikeAsync(string userId, DateTime nowUtc);
}
