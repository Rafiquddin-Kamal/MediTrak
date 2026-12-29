using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;

namespace MediTrack.Web.Services;

/// <summary>
/// F17 business rules (and F18's "acknowledge before saving"):
///  - only the treating doctor of an F8 visit, while they have access to the record (F12), writes or edits its prescription; a visit has one prescription;
///  - it has 1 to 20 different active medicines, each with a dosage, frequency, duration (1–365 days) and quantity (at least 1);
///  - every edit saves a new version with a new verification code; old versions are read-only;
///  - it cannot be edited once a pharmacy has filled part of it;
///  - the server repeats the F18 check on every save and refuses it until each alert is acknowledged;
///    who acknowledged it, and when, is stored with the prescription;
///  - patients see their own prescriptions, doctors those of patients whose record they may see (IRecordAccessPolicy).
/// </summary>
public class PrescriptionService : IPrescriptionService
{
    public const int MaxItems = 20;
    public const int MaxDurationDays = 365;
    public const int MaxItemQuantity = 1000;
    public const int MaxTextLength = 100;
    public const int MaxInstructionsLength = 300;
    private const int CodeAttempts = 3;

    private readonly IPrescriptionRepository _prescriptions;
    private readonly IEncounterRepository _encounters;
    private readonly IMedicineRepository _medicines;
    private readonly IUserRepository _users;
    private readonly IPrescriptionSafetyService _safety;
    private readonly IRecordAccessPolicy _access;
    private readonly INotificationService _notifications;
    private readonly TimeProvider _time;
    private readonly ILogger<PrescriptionService> _logger;

    public PrescriptionService(
        IPrescriptionRepository prescriptions,
        IEncounterRepository encounters,
        IMedicineRepository medicines,
        IUserRepository users,
        IPrescriptionSafetyService safety,
        IRecordAccessPolicy access,
        INotificationService notifications,
        TimeProvider time,
        ILogger<PrescriptionService> logger)
    {
        _prescriptions = prescriptions;
        _encounters = encounters;
        _medicines = medicines;
        _users = users;
        _safety = safety;
        _access = access;
        _notifications = notifications;
        _time = time;
        _logger = logger;
    }

    // ---------------------------------------------------------------- reading

    public async Task<PharmacyResult<IReadOnlyList<Prescription>>> GetMineAsync(RecordActor actor) =>
        actor.Role != Role.Patient
            ? Fail<IReadOnlyList<Prescription>>(PharmacyOutcome.AccessDenied, "Only patients have their own prescriptions.")
            : PharmacyResult<IReadOnlyList<Prescription>>.Ok(await _prescriptions.GetLatestByPatientAsync(actor.Id));

    public async Task<PharmacyResult<PrescriptionDetails>> GetAsync(RecordActor actor, string prescriptionId)
    {
        var prescription = IsObjectId(prescriptionId) ? await _prescriptions.GetByIdAsync(prescriptionId) : null;
        if (prescription is null)
            return Fail<PrescriptionDetails>(PharmacyOutcome.NotFound, "Prescription not found.");
        if (!await _access.CanViewAsync(actor, prescription.PatientId, RecordArea.Prescription))
            return Fail<PrescriptionDetails>(PharmacyOutcome.AccessDenied, "You do not have access to this prescription.");

        return PharmacyResult<PrescriptionDetails>.Ok(
            new PrescriptionDetails(prescription, await _prescriptions.GetVersionsAsync(prescription.EncounterId)));
    }

    public async Task<PharmacyResult<Prescription>> GetForVisitAsync(RecordActor actor, string encounterId)
    {
        var encounter = IsObjectId(encounterId) ? await _encounters.GetByIdAsync(encounterId) : null;
        if (encounter is null)
            return Fail<Prescription>(PharmacyOutcome.NotFound, "Visit record not found.");
        if (!await _access.CanViewAsync(actor, encounter.PatientId, RecordArea.Prescription))
            return Fail<Prescription>(PharmacyOutcome.AccessDenied, "You do not have access to this patient's record.");

        var latest = await _prescriptions.GetLatestByEncounterAsync(encounterId);
        return latest is null
            ? Fail<Prescription>(PharmacyOutcome.NotFound, "No prescription was written for this visit.")
            : PharmacyResult<Prescription>.Ok(latest);
    }

    public async Task<PharmacyResult<PrescriptionDraft>> GetNewDraftAsync(RecordActor actor, string encounterId)
    {
        var encounter = await GetOwnVisitAsync(actor, encounterId);
        if (!encounter.Succeeded) return Fail<PrescriptionDraft>(encounter.Outcome, encounter.Message!);
        if (await _prescriptions.GetLatestByEncounterAsync(encounterId) is not null)
            return Fail<PrescriptionDraft>(PharmacyOutcome.Duplicate, AlreadyPrescribed);
        return await BuildDraftAsync(encounter.Value!, null);
    }

    public async Task<PharmacyResult<PrescriptionDraft>> GetEditDraftAsync(RecordActor actor, string prescriptionId)
    {
        var editable = await GetEditableAsync(actor, prescriptionId);
        if (!editable.Succeeded) return Fail<PrescriptionDraft>(editable.Outcome, editable.Message!);
        var encounter = await GetOwnVisitAsync(actor, editable.Value!.EncounterId);
        return encounter.Succeeded
            ? await BuildDraftAsync(encounter.Value!, editable.Value)
            : Fail<PrescriptionDraft>(encounter.Outcome, encounter.Message!);
    }

    private async Task<PharmacyResult<PrescriptionDraft>> BuildDraftAsync(Encounter encounter, Prescription? current)
    {
        var patient = await _users.GetByIdAsync(encounter.PatientId);
        return PharmacyResult<PrescriptionDraft>.Ok(new PrescriptionDraft(
            encounter, patient?.Name ?? "Patient", await _medicines.SearchAsync(null, includeInactive: false), current));
    }

    // ---------------------------------------------------------------- writing

    public async Task<PharmacyResult<PrescriptionSave>> CreateAsync(RecordActor actor, string encounterId,
        IReadOnlyList<PrescriptionItemInput> items, IReadOnlyCollection<string> acknowledgedAlerts)
    {
        var encounter = await GetOwnVisitAsync(actor, encounterId);
        if (!encounter.Succeeded) return Fail<PrescriptionSave>(encounter.Outcome, encounter.Message!);
        return await SaveAsync(actor, encounter.Value!, previous: null, items, acknowledgedAlerts);
    }

    public async Task<PharmacyResult<PrescriptionSave>> EditAsync(RecordActor actor, string prescriptionId,
        IReadOnlyList<PrescriptionItemInput> items, IReadOnlyCollection<string> acknowledgedAlerts)
    {
        var editable = await GetEditableAsync(actor, prescriptionId);
        if (!editable.Succeeded) return Fail<PrescriptionSave>(editable.Outcome, editable.Message!);
        var encounter = await GetOwnVisitAsync(actor, editable.Value!.EncounterId);
        if (!encounter.Succeeded) return Fail<PrescriptionSave>(encounter.Outcome, encounter.Message!);
        return await SaveAsync(actor, encounter.Value!, editable.Value, items, acknowledgedAlerts);
    }

    private async Task<PharmacyResult<PrescriptionSave>> SaveAsync(RecordActor actor, Encounter encounter, Prescription? previous,
        IReadOnlyList<PrescriptionItemInput> items, IReadOnlyCollection<string> acknowledgedAlerts)
    {
        var error = Validate(items);
        if (error is not null) return Fail<PrescriptionSave>(PharmacyOutcome.Invalid, error);

        var medicines = (await _medicines.GetByIdsAsync(items.Select(i => i.MedicineId).ToList())).ToDictionary(m => m.Id!);
        if (items.Any(i => !medicines.TryGetValue(i.MedicineId, out var m) || !m.IsActive))
            return Fail<PrescriptionSave>(PharmacyOutcome.Invalid, "A chosen medicine is no longer in the catalog. Choose another one.");

        // F18: checked here, on the server, whatever the form showed. A changed medicine gives a new alert key,
        // so an old tick cannot cover a new risk.
        var alerts = await _safety.CheckAsync(encounter.PatientId, items.Select(i => medicines[i.MedicineId]).ToList());
        if (alerts.Any(a => !acknowledgedAlerts.Contains(a.Key)))
            return new PharmacyResult<PrescriptionSave>(PharmacyOutcome.NeedsAcknowledgement, new PrescriptionSave(null, alerts),
                "Read and acknowledge every safety alert before saving.");

        var now = _time.GetUtcNow().UtcDateTime;
        foreach (var alert in alerts)
            (alert.AcknowledgedByDoctorId, alert.AcknowledgedByName, alert.AcknowledgedAt) = (actor.Id, actor.Name, now);

        var patient = await _users.GetByIdAsync(encounter.PatientId);
        var prescription = new Prescription
        {
            Id = ObjectId.GenerateNewId().ToString(),
            EncounterId = encounter.Id!,
            Version = (previous?.Version ?? 0) + 1,
            PatientId = encounter.PatientId,
            PatientName = patient?.Name ?? "Patient",
            DoctorId = actor.Id,
            DoctorName = encounter.DoctorName,
            Items = items.Select(i => ToItem(i, medicines[i.MedicineId])).ToList(),
            Alerts = alerts.ToList(),
            CreatedAt = now
        };

        var written = PrescriptionWriteResult.CodeTaken;
        for (var attempt = 0; attempt < CodeAttempts && written == PrescriptionWriteResult.CodeTaken; attempt++)
        {
            prescription.VerificationCode = Prescription.NewVerificationCode();
            written = previous is null
                ? await _prescriptions.CreateAsync(prescription)
                : await _prescriptions.AddVersionAsync(previous.Id!, prescription);
        }

        switch (written)
        {
            case PrescriptionWriteResult.Saved:
                await NotifyPatientAsync(prescription);
                return PharmacyResult<PrescriptionSave>.Ok(new PrescriptionSave(prescription, alerts));
            case PrescriptionWriteResult.TransactionsUnsupported:
                return Fail<PrescriptionSave>(PharmacyOutcome.DatabaseUnavailable,
                    "Editing a prescription needs MongoDB transactions, which require a replica set (see README section 2).");
            case PrescriptionWriteResult.Conflict:
                return previous is null
                    ? Fail<PrescriptionSave>(PharmacyOutcome.Duplicate, AlreadyPrescribed)
                    : Fail<PrescriptionSave>(PharmacyOutcome.Changed, "This prescription was edited or filled a moment ago. Open it again.");
            default:
                return Fail<PrescriptionSave>(PharmacyOutcome.Changed, "The prescription could not be saved. Try again.");
        }
    }

    // ---------------------------------------------------------------- helpers

    private const string AlreadyPrescribed = "This visit already has a prescription. Edit it instead.";

    private async Task<PharmacyResult<Encounter>> GetOwnVisitAsync(RecordActor actor, string encounterId)
    {
        if (actor.Role != Role.Doctor)
            return Fail<Encounter>(PharmacyOutcome.AccessDenied, "Only doctors can write prescriptions.");
        var encounter = IsObjectId(encounterId) ? await _encounters.GetByIdAsync(encounterId) : null;
        if (encounter is null)
            return Fail<Encounter>(PharmacyOutcome.NotFound, "Visit record not found.");
        if (encounter.DoctorId != actor.Id)
            return Fail<Encounter>(PharmacyOutcome.AccessDenied, $"Only {encounter.DoctorName}, the treating doctor, can prescribe for this visit.");
        // F12: the form and its safety alerts show clinical data, so a revocation also stops the treating doctor.
        return await _access.CanViewAsync(actor, encounter.PatientId, RecordArea.Prescription)
            ? PharmacyResult<Encounter>.Ok(encounter)
            : Fail<Encounter>(PharmacyOutcome.AccessDenied, "You do not have access to this patient's record.");
    }

    private async Task<PharmacyResult<Prescription>> GetEditableAsync(RecordActor actor, string prescriptionId)
    {
        if (actor.Role != Role.Doctor)
            return Fail<Prescription>(PharmacyOutcome.AccessDenied, "Only doctors can edit prescriptions.");
        var prescription = IsObjectId(prescriptionId) ? await _prescriptions.GetByIdAsync(prescriptionId) : null;
        if (prescription is null)
            return Fail<Prescription>(PharmacyOutcome.NotFound, "Prescription not found.");
        if (prescription.CanBeEditedBy(actor.Id))
            return PharmacyResult<Prescription>.Ok(prescription);

        if (prescription.DoctorId != actor.Id)
            return Fail<Prescription>(PharmacyOutcome.AccessDenied, $"Only {prescription.DoctorName}, who wrote it, can edit this prescription.");
        return Fail<Prescription>(PharmacyOutcome.Changed, prescription.IsLatest
            ? "A pharmacy has already filled part of this prescription, so it can no longer be edited."
            : "This is an old version. Open the latest version to edit it.");
    }

    private static string? Validate(IReadOnlyList<PrescriptionItemInput> items)
    {
        if (items.Count == 0) return "Add at least one medicine.";
        if (items.Count > MaxItems) return $"A prescription can have at most {MaxItems} medicines.";
        if (items.Any(i => !IsObjectId(i.MedicineId))) return "Choose a medicine on every row.";
        if (items.DistinctBy(i => i.MedicineId).Count() != items.Count) return "Each medicine can be listed only once.";
        if (items.Any(i => string.IsNullOrWhiteSpace(i.Dosage) || string.IsNullOrWhiteSpace(i.Frequency)))
            return "Enter the dosage and frequency of every medicine.";
        if (items.Any(i => i.Dosage.Trim().Length > MaxTextLength || i.Frequency.Trim().Length > MaxTextLength))
            return $"The dosage and frequency can have at most {MaxTextLength} characters.";
        if (items.Any(i => i.DurationDays is < 1 or > MaxDurationDays)) return $"The duration must be between 1 and {MaxDurationDays} days.";
        if (items.Any(i => i.Quantity is < 1 or > MaxItemQuantity)) return $"The quantity must be between 1 and {MaxItemQuantity}.";
        if (items.Any(i => i.Instructions?.Trim().Length > MaxInstructionsLength))
            return $"Instructions can have at most {MaxInstructionsLength} characters.";
        return null;
    }

    private static PrescriptionItem ToItem(PrescriptionItemInput input, Medicine medicine) => new()
    {
        MedicineId = medicine.Id!,
        GenericName = medicine.GenericName,
        BrandName = medicine.BrandName,
        Strength = medicine.Strength,
        Form = medicine.Form,
        Dosage = input.Dosage.Trim(),
        Frequency = input.Frequency.Trim(),
        DurationDays = input.DurationDays,
        Quantity = input.Quantity,
        Instructions = string.IsNullOrWhiteSpace(input.Instructions) ? null : input.Instructions.Trim()
    };

    /// <summary>The prescription is already saved, so a failure here is only logged. The code itself is not put in the message.</summary>
    private async Task NotifyPatientAsync(Prescription prescription)
    {
        try
        {
            await _notifications.SendAsync(prescription.PatientId, NotificationCategory.Prescription,
                prescription.Version == 1 ? "New prescription" : "Prescription updated",
                $"{prescription.DoctorName} {(prescription.Version == 1 ? "wrote you a prescription" : "changed your prescription; the old verification code no longer works")}.",
                $"/Prescription/Details/{prescription.Id}");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not notify the patient about prescription {PrescriptionId}.", prescription.Id);
        }
    }

    private static bool IsObjectId(string? id) => ObjectId.TryParse(id, out _);

    private static PharmacyResult<T> Fail<T>(PharmacyOutcome outcome, string message) => PharmacyResult<T>.Fail(outcome, message);
}
