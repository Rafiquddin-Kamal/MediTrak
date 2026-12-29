using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

/// <summary>F12 – consent decisions and the access log. There is deliberately no way to change or delete a log entry.</summary>
public interface IRecordAccessRepository
{
    Task<AccessConsent?> GetConsentAsync(string patientId, string doctorId);
    Task<List<AccessConsent>> GetConsentsAsync(string patientId);

    /// <summary>Creates or replaces the patient's decision about this doctor.</summary>
    Task SetConsentAsync(string patientId, string doctorId, string doctorName, ConsentStatus status, DateTime nowUtc);

    Task AddLogAsync(AccessLog entry);

    /// <summary>The doctor's latest emergency request for this patient made after <paramref name="afterUtc"/>.</summary>
    Task<AccessLog?> GetLatestEmergencyAsync(string patientId, string doctorId, DateTime afterUtc);

    /// <summary>Entries by everybody except the patient, newest first.</summary>
    Task<List<AccessLog>> GetLogAsync(string patientId, int skip, int limit);
}
