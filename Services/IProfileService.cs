using MediTrack.Web.Models;

namespace MediTrack.Web.Services;

/// <summary>Business operations for doctor and patient profiles.</summary>
public interface IProfileService
{
    Task<PatientProfile> EnsurePatientProfileAsync(string patientUserId);
    Task<PatientProfile?> GetPatientProfileAsync(string patientUserId);
    Task<bool> UpdatePatientProfileAsync(string patientUserId, string name, string? phone, DateTime? dateOfBirth, string? address);
    Task<DoctorProfile?> GetDoctorProfileAsync(string doctorUserId);
    Task<DoctorProfile?> CreateDoctorProfileAsync(DoctorProfile profile);
    Task<bool> UpdateDoctorProfileAsync(DoctorProfile profile);
}
