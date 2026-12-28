using MediTrack.Web.Models;

namespace MediTrack.Web.Services;

/// <summary>What the doctor enters for one medicine.</summary>
public record PrescriptionItemInput(string MedicineId, string Dosage, string Frequency, int DurationDays, int Quantity, string? Instructions);

/// <summary>Prescription is null when saving was refused; Alerts then lists what the doctor must acknowledge first.</summary>
public record PrescriptionSave(Prescription? Prescription, IReadOnlyList<InteractionAlert> Alerts);

/// <summary>What the form needs: the visit, the medicines to choose from, and the version being edited (null for a new one).</summary>
public record PrescriptionDraft(Encounter Encounter, string PatientName, IReadOnlyList<Medicine> Medicines, Prescription? Current);

public record PrescriptionDetails(Prescription Prescription, IReadOnlyList<Prescription> Versions);

/// <summary>F17 – E-Prescription Management.</summary>
public interface IPrescriptionService
{
    /// <summary>The patient's own prescriptions (latest versions).</summary>
    Task<PharmacyResult<IReadOnlyList<Prescription>>> GetMineAsync(RecordActor actor);

    Task<PharmacyResult<PrescriptionDetails>> GetAsync(RecordActor actor, string prescriptionId);

    /// <summary>The visit's latest prescription; NotFound if there is none yet.</summary>
    Task<PharmacyResult<Prescription>> GetForVisitAsync(RecordActor actor, string encounterId);

    Task<PharmacyResult<PrescriptionDraft>> GetNewDraftAsync(RecordActor actor, string encounterId);

    Task<PharmacyResult<PrescriptionDraft>> GetEditDraftAsync(RecordActor actor, string prescriptionId);

    /// <summary>Saves version 1. acknowledgedAlerts holds the keys of the alerts the doctor ticked.</summary>
    Task<PharmacyResult<PrescriptionSave>> CreateAsync(RecordActor actor, string encounterId,
        IReadOnlyList<PrescriptionItemInput> items, IReadOnlyCollection<string> acknowledgedAlerts);

    /// <summary>Saves the next version; the previous one becomes read-only.</summary>
    Task<PharmacyResult<PrescriptionSave>> EditAsync(RecordActor actor, string prescriptionId,
        IReadOnlyList<PrescriptionItemInput> items, IReadOnlyCollection<string> acknowledgedAlerts);
}
