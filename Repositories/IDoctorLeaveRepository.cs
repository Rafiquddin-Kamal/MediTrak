using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

public interface IDoctorLeaveRepository
{
    Task CreateLeavePeriodIfAbsentAsync(DoctorLeavePeriod period);
    Task<List<DoctorLeavePeriod>> GetOverlappingLeavePeriodsAsync(string doctorId, DateTime fromUtc, DateTime toUtc);
    Task<bool> CreateIfAbsentAsync(DoctorLeaveCase item);
    Task<DoctorLeaveCase?> GetByIdAsync(string id);
    Task<List<DoctorLeaveCase>> GetForPatientAsync(string patientId);
    Task<List<DoctorLeaveCase>> GetEscalatedAsync();
    Task<List<DoctorLeaveCase>> GetOverdueAsync(DateTime nowUtc);
    Task<bool> TryEscalateAsync(string id, DateTime nowUtc);
    Task<bool> ResolveAsync(string id, DoctorLeaveCaseStatus status, DateTime nowUtc);
}
