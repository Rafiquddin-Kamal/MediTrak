using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

public interface IDoctorLeaveRepository
{
    Task CreateLeavePeriodIfAbsentAsync(DoctorLeavePeriod period);
    Task<List<DoctorLeavePeriod>> GetOverlappingLeavePeriodsAsync(string doctorId, DateTime fromUtc, DateTime toUtc);
    Task<bool> CreateIfAbsentAsync(DoctorLeaveCase item);
    Task<DoctorLeaveCase?> GetByIdAsync(string id);
    /// <summary>F14: true while the patient still has to decide about the appointment at this start time.</summary>
    Task<bool> HasOpenCaseAsync(string appointmentId, DateTime startUtc);
    Task<List<DoctorLeaveCase>> GetForPatientAsync(string patientId);
    Task<List<DoctorLeaveCase>> GetEscalatedAsync();
    Task<List<DoctorLeaveCase>> GetOverdueAsync(DateTime nowUtc);
    Task<bool> TryEscalateAsync(string id, DateTime nowUtc);
    Task<bool> ResolveAsync(string id, DoctorLeaveCaseStatus status, DateTime nowUtc);
}
