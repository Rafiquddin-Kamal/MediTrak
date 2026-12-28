using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

public enum PrescriptionWriteResult
{
    Saved,
    /// <summary>The visit already has a prescription, or someone edited or filled this one first.</summary>
    Conflict,
    /// <summary>The random verification code is already used; try again with another one.</summary>
    CodeTaken,
    TransactionsUnsupported
}

public interface IPrescriptionRepository
{
    Task<Prescription?> GetByIdAsync(string id);

    Task<Prescription?> GetLatestByEncounterAsync(string encounterId);

    /// <summary>Any version with this code, so a pharmacist can be told that an old version was replaced.</summary>
    Task<Prescription?> GetByCodeAsync(string verificationCode);

    /// <summary>All versions for a visit, newest first.</summary>
    Task<List<Prescription>> GetVersionsAsync(string encounterId);

    /// <summary>The latest version of each of the patient's prescriptions, newest first.</summary>
    Task<List<Prescription>> GetLatestByPatientAsync(string patientId);

    Task<PrescriptionWriteResult> CreateAsync(Prescription prescription);

    /// <summary>
    /// In one transaction: retires the previous version, only if it is still the latest and nothing has been
    /// dispensed, and inserts the next one.
    /// </summary>
    Task<PrescriptionWriteResult> AddVersionAsync(string previousId, Prescription next);
}
