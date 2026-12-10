using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

public interface IEncounterRepository
{
    Task<Encounter?> GetByIdAsync(string id);

    /// <summary>All visits of one patient, newest first.</summary>
    Task<List<Encounter>> GetByPatientAsync(string patientId);

    Task CreateAsync(Encounter encounter);

    /// <summary>
    /// Saves the clinical fields only if the record still belongs to <paramref name="doctorId"/>
    /// and was created after <paramref name="editableIfCreatedAfterUtc"/>.
    /// Returns false when that condition no longer holds (enforces the 24-hour rule in the database too).
    /// </summary>
    Task<bool> UpdateClinicalFieldsAsync(Encounter encounter, string doctorId, DateTime editableIfCreatedAfterUtc);
}
