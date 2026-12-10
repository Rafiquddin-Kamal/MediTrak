using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

public interface IMedicalHistoryRepository
{
    Task<MedicalHistoryItem?> GetByIdAsync(string id);

    Task<List<MedicalHistoryItem>> GetByPatientAsync(string patientId);

    Task<List<MedicalHistoryItem>> GetActiveAllergiesAsync(string patientId);

    /// <summary>True if the patient already has an active entry of this type with the same description.</summary>
    Task<bool> ActiveDuplicateExistsAsync(string patientId, HistoryItemType type, string normalizedDescription, string? excludeId = null);

    /// <summary>Returns false if the unique index rejected it as a duplicate.</summary>
    Task<bool> CreateAsync(MedicalHistoryItem item);

    /// <summary>Saves the editable fields only while the 24-hour window is open for the recording doctor.</summary>
    Task<bool> UpdateDetailsAsync(MedicalHistoryItem item, string doctorId, DateTime editableIfCreatedAfterUtc);

    /// <summary>Marks an active entry as resolved; returns false if it was not active.</summary>
    Task<bool> ResolveAsync(string id, string resolvedByName, DateTime resolvedAtUtc);
}
