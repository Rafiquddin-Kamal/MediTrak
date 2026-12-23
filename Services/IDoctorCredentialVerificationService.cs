using MediTrack.Web.Models;
using MediTrack.Web.Models.ViewModels;

namespace MediTrack.Web.Services;

public interface IDoctorCredentialVerificationService
{
    Task<IReadOnlyList<DoctorVerificationListItemViewModel>> GetDoctorsAsync();
    Task<bool> ReviewAsync(string doctorId, DoctorVerificationStatus decision, string? reason, string adminUserId);
    Task<int> ProcessExpiredLicencesAsync(CancellationToken cancellationToken = default);
}
