using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

/// <summary>Patient profile IDs are the corresponding users._id values used by F8.</summary>
public interface IPatientProfileRepository
{
    Task<PatientProfile?> GetByUserIdAsync(string userId);
    Task CreateAsync(PatientProfile profile);
    Task ReplaceAsync(PatientProfile profile);
}
