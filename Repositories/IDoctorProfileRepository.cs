using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

/// <summary>Doctor profile IDs are the corresponding users._id values.</summary>
public interface IDoctorProfileRepository
{
    Task<DoctorProfile?> GetByUserIdAsync(string userId);
    Task<DoctorProfile?> GetByLicenceNumberAsync(string licenceNumber);
    Task<List<DoctorProfile>> GetAllAsync();
    Task<List<DoctorProfile>> GetExpiredApprovedAsync(DateTime todayUtc);
    Task<bool> TryUpdateVerificationAsync(string userId, DoctorVerificationStatus expectedStatus,
        DoctorVerificationStatus newStatus, string? reason, string? reviewedByUserId, DateTime nowUtc);
    Task<List<DoctorProfile>> GetByDepartmentAsync(string departmentId, DoctorVerificationStatus? status = null);
    Task<List<DoctorProfile>> GetByVerificationStatusAsync(DoctorVerificationStatus status);

    /// <summary>
    /// F4: Approved profiles, optionally only one specialty (compared ignoring case) and only fees up to
    /// <paramref name="maxFee"/> inclusive. Whether the doctor's user account is active is checked by the service.
    /// </summary>
    Task<List<DoctorProfile>> SearchApprovedAsync(string? specialty, decimal? maxFee);

    /// <summary>F4: the distinct specialties of Approved doctors, for the search filter.</summary>
    Task<List<string>> GetApprovedSpecialtiesAsync();
    Task CreateAsync(DoctorProfile profile);
    Task ReplaceAsync(DoctorProfile profile);
}
