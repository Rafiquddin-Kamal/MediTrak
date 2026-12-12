using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

/// <summary>Doctor profile IDs are the corresponding users._id values.</summary>
public interface IDoctorProfileRepository
{
    Task<DoctorProfile?> GetByUserIdAsync(string userId);
    Task<DoctorProfile?> GetByLicenceNumberAsync(string licenceNumber);
    Task<List<DoctorProfile>> GetByDepartmentAsync(string departmentId, DoctorVerificationStatus? status = null);
    Task<List<DoctorProfile>> GetByVerificationStatusAsync(DoctorVerificationStatus status);
    Task CreateAsync(DoctorProfile profile);
    Task ReplaceAsync(DoctorProfile profile);
}
