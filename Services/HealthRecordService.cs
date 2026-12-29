using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;

namespace MediTrack.Web.Services;

/// <summary>
/// F8 business rules:
///  - only doctors write records; patients read their own (see IRecordAccessPolicy);
///  - a visit record (and a history entry) can be edited only by the doctor who created it,
///    and only within 24 hours – afterwards it is read-only;
///  - diagnosis codes must be valid ICD-10 and are stored upper-case;
///  - visit dates and onset dates cannot be in the future;
///  - blood pressure needs both values, with systolic above diastolic; every vital sign must be realistic;
///  - a patient cannot have two active entries of the same type with the same description;
///  - allergies need a severity; severity and reaction are cleared for other types;
///  - any doctor with access can mark an active entry as resolved (it stays in the history).
/// </summary>
public class HealthRecordService : IHealthRecordService
{
    private const int PatientSearchLimit = 25;
    private static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(5);

    private readonly IUserRepository _users;
    private readonly IEncounterRepository _encounters;
    private readonly IMedicalHistoryRepository _history;
    private readonly IRecordAccessPolicy _access;
    private readonly TimeProvider _time;
    private readonly ClinicTime _clinicTime;

    public HealthRecordService(
        IUserRepository users,
        IEncounterRepository encounters,
        IMedicalHistoryRepository history,
        IRecordAccessPolicy access,
        TimeProvider time,
        ClinicTime clinicTime)
    {
        _users = users;
        _encounters = encounters;
        _history = history;
        _access = access;
        _time = time;
        _clinicTime = clinicTime;
    }

    private DateTime UtcNow => _time.GetUtcNow().UtcDateTime;

    // ---------------------------------------------------------------- reading

    public async Task<RecordResult<IReadOnlyList<User>>> SearchPatientsAsync(RecordActor actor, string? query)
    {
        if (actor.Role != Role.Doctor)
            return RecordResult<IReadOnlyList<User>>.Fail(RecordOutcome.AccessDenied, "Only doctors can search patients.");

        var patients = await _users.SearchByRoleAsync(Role.Patient, query, PatientSearchLimit);
        return RecordResult<IReadOnlyList<User>>.Ok(patients);
    }

    public async Task<RecordResult<User>> GetPatientAsync(RecordActor actor, string patientId)
    {
        if (!IsObjectId(patientId))
            return RecordResult<User>.Fail(RecordOutcome.NotFound, "Patient not found.");

        var patient = await _users.GetByIdAsync(patientId);
        if (patient is null || patient.Role != Role.Patient)
            return RecordResult<User>.Fail(RecordOutcome.NotFound, "Patient not found.");

        if (!await _access.CanViewAsync(actor, patientId, RecordArea.HealthRecord))
            return RecordResult<User>.Fail(RecordOutcome.AccessDenied, "You do not have access to this patient's record.");

        return RecordResult<User>.Ok(patient);
    }

    public async Task<RecordResult<PatientRecord>> GetRecordAsync(RecordActor actor, string patientId)
    {
        var patientResult = await GetPatientAsync(actor, patientId);
        if (!patientResult.Succeeded)
            return RecordResult<PatientRecord>.Fail(patientResult.Outcome, patientResult.Message!);

        var encounters = await _encounters.GetByPatientAsync(patientId);
        var history = await _history.GetByPatientAsync(patientId);
        var activeAllergies = history
            .Where(h => h.Type == HistoryItemType.Allergy && h.Status == HistoryItemStatus.Active)
            .OrderByDescending(h => h.Severity)
            .ThenBy(h => h.Description)
            .ToList();

        var record = new PatientRecord(
            patientResult.Value!,
            encounters,
            history,
            activeAllergies,
            BuildTimeline(encounters, history));

        return RecordResult<PatientRecord>.Ok(record);
    }

    public async Task<RecordResult<Encounter>> GetEncounterAsync(RecordActor actor, string encounterId)
    {
        if (!IsObjectId(encounterId))
            return RecordResult<Encounter>.Fail(RecordOutcome.NotFound, "Visit record not found.");

        var encounter = await _encounters.GetByIdAsync(encounterId);
        if (encounter is null)
            return RecordResult<Encounter>.Fail(RecordOutcome.NotFound, "Visit record not found.");

        if (!await _access.CanViewAsync(actor, encounter.PatientId, RecordArea.Visit))
            return RecordResult<Encounter>.Fail(RecordOutcome.AccessDenied, "You do not have access to this patient's record.");

        return RecordResult<Encounter>.Ok(encounter);
    }

    public async Task<RecordResult<MedicalHistoryItem>> GetHistoryItemAsync(RecordActor actor, string itemId)
    {
        if (!IsObjectId(itemId))
            return RecordResult<MedicalHistoryItem>.Fail(RecordOutcome.NotFound, "History entry not found.");

        var item = await _history.GetByIdAsync(itemId);
        if (item is null)
            return RecordResult<MedicalHistoryItem>.Fail(RecordOutcome.NotFound, "History entry not found.");

        if (!await _access.CanViewAsync(actor, item.PatientId, RecordArea.HistoryEntry))
            return RecordResult<MedicalHistoryItem>.Fail(RecordOutcome.AccessDenied, "You do not have access to this patient's record.");

        return RecordResult<MedicalHistoryItem>.Ok(item);
    }

    public async Task<IReadOnlyList<MedicalHistoryItem>> GetActiveAllergiesAsync(string patientId)
    {
        if (!IsObjectId(patientId))
            return Array.Empty<MedicalHistoryItem>();

        return await _history.GetActiveAllergiesAsync(patientId);
    }

    // ---------------------------------------------------------------- visits (encounters)

    public async Task<RecordResult<Encounter>> CreateEncounterAsync(RecordActor actor, string patientId, EncounterInput input)
    {
        if (actor.Role != Role.Doctor)
            return RecordResult<Encounter>.Fail(RecordOutcome.AccessDenied, "Only doctors can record visits.");

        var patientResult = await GetPatientAsync(actor, patientId);
        if (!patientResult.Succeeded)
            return RecordResult<Encounter>.Fail(patientResult.Outcome, patientResult.Message!);

        var now = UtcNow;
        var error = ValidateEncounter(input, now);
        if (error is not null)
            return RecordResult<Encounter>.Fail(RecordOutcome.Invalid, error);

        var encounter = new Encounter
        {
            PatientId = patientId,
            DoctorId = actor.Id,
            DoctorName = actor.Name,
            CreatedAt = now
        };
        ApplyEncounterInput(encounter, input);

        await _encounters.CreateAsync(encounter);
        return RecordResult<Encounter>.Ok(encounter);
    }

    public async Task<RecordResult<Encounter>> UpdateEncounterAsync(RecordActor actor, string encounterId, EncounterInput input)
    {
        if (actor.Role != Role.Doctor)
            return RecordResult<Encounter>.Fail(RecordOutcome.AccessDenied, "Only doctors can edit visit records.");

        var found = await GetEncounterAsync(actor, encounterId);
        if (!found.Succeeded)
            return found;

        var encounter = found.Value!;
        var now = UtcNow;

        if (encounter.DoctorId != actor.Id)
            return RecordResult<Encounter>.Fail(RecordOutcome.NotTreatingDoctor,
                $"Only {encounter.DoctorName}, the treating doctor, can edit this visit record.");

        if (encounter.IsLocked(now))
            return RecordResult<Encounter>.Fail(RecordOutcome.Locked,
                "This visit record is locked: records can only be edited within 24 hours of being created.");

        var error = ValidateEncounter(input, now);
        if (error is not null)
            return RecordResult<Encounter>.Fail(RecordOutcome.Invalid, error);

        ApplyEncounterInput(encounter, input);
        encounter.UpdatedAt = now;

        // The database re-checks owner and time, so a save that races past the 24-hour mark is still refused.
        var saved = await _encounters.UpdateClinicalFieldsAsync(encounter, actor.Id, now - Encounter.EditWindow);
        if (!saved)
            return RecordResult<Encounter>.Fail(RecordOutcome.Locked,
                "This visit record is locked: records can only be edited within 24 hours of being created.");

        return RecordResult<Encounter>.Ok(encounter);
    }

    // ---------------------------------------------------------------- medical history

    public async Task<RecordResult<MedicalHistoryItem>> AddHistoryItemAsync(RecordActor actor, string patientId, HistoryItemInput input)
    {
        if (actor.Role != Role.Doctor)
            return RecordResult<MedicalHistoryItem>.Fail(RecordOutcome.AccessDenied, "Only doctors can add medical history.");

        var patientResult = await GetPatientAsync(actor, patientId);
        if (!patientResult.Succeeded)
            return RecordResult<MedicalHistoryItem>.Fail(patientResult.Outcome, patientResult.Message!);

        var now = UtcNow;
        var error = ValidateHistoryItem(input, now);
        if (error is not null)
            return RecordResult<MedicalHistoryItem>.Fail(RecordOutcome.Invalid, error);

        var normalized = MedicalHistoryItem.Normalize(input.Description);
        if (await _history.ActiveDuplicateExistsAsync(patientId, input.Type, normalized))
            return RecordResult<MedicalHistoryItem>.Fail(RecordOutcome.Duplicate, DuplicateMessage(input));

        var item = new MedicalHistoryItem
        {
            PatientId = patientId,
            Type = input.Type,
            Status = HistoryItemStatus.Active,
            RecordedByDoctorId = actor.Id,
            RecordedByName = actor.Name,
            CreatedAt = now
        };
        ApplyHistoryInput(item, input);

        // The unique index catches a duplicate saved by someone else at the same moment.
        if (!await _history.CreateAsync(item))
            return RecordResult<MedicalHistoryItem>.Fail(RecordOutcome.Duplicate, DuplicateMessage(input));

        return RecordResult<MedicalHistoryItem>.Ok(item);
    }

    public async Task<RecordResult<MedicalHistoryItem>> UpdateHistoryItemAsync(RecordActor actor, string itemId, HistoryItemInput input)
    {
        if (actor.Role != Role.Doctor)
            return RecordResult<MedicalHistoryItem>.Fail(RecordOutcome.AccessDenied, "Only doctors can edit medical history.");

        var found = await GetHistoryItemAsync(actor, itemId);
        if (!found.Succeeded)
            return found;

        var item = found.Value!;
        var now = UtcNow;

        if (item.RecordedByDoctorId != actor.Id)
            return RecordResult<MedicalHistoryItem>.Fail(RecordOutcome.NotTreatingDoctor,
                $"Only {item.RecordedByName}, who recorded this entry, can edit it.");

        if (!item.CanBeEditedBy(actor.Id, now))
            return RecordResult<MedicalHistoryItem>.Fail(RecordOutcome.Locked,
                "This entry is locked: history entries can only be corrected within 24 hours, and resolved entries cannot be changed. Add a new entry instead.");

        // The type of an entry never changes; only its details can be corrected.
        var correctedInput = input with { Type = item.Type };
        var error = ValidateHistoryItem(correctedInput, now);
        if (error is not null)
            return RecordResult<MedicalHistoryItem>.Fail(RecordOutcome.Invalid, error);

        var normalized = MedicalHistoryItem.Normalize(correctedInput.Description);
        if (await _history.ActiveDuplicateExistsAsync(item.PatientId, item.Type, normalized, excludeId: item.Id))
            return RecordResult<MedicalHistoryItem>.Fail(RecordOutcome.Duplicate, DuplicateMessage(correctedInput));

        ApplyHistoryInput(item, correctedInput);
        item.UpdatedAt = now;

        if (!await _history.UpdateDetailsAsync(item, actor.Id, now - MedicalHistoryItem.EditWindow))
            return RecordResult<MedicalHistoryItem>.Fail(RecordOutcome.Locked,
                "This entry could not be saved: it is locked, was resolved, or duplicates another active entry.");

        return RecordResult<MedicalHistoryItem>.Ok(item);
    }

    public async Task<RecordResult<MedicalHistoryItem>> ResolveHistoryItemAsync(RecordActor actor, string itemId)
    {
        if (actor.Role != Role.Doctor)
            return RecordResult<MedicalHistoryItem>.Fail(RecordOutcome.AccessDenied, "Only doctors can update medical history.");

        var found = await GetHistoryItemAsync(actor, itemId);
        if (!found.Succeeded)
            return found;

        var item = found.Value!;
        if (item.Status == HistoryItemStatus.Resolved)
            return RecordResult<MedicalHistoryItem>.Fail(RecordOutcome.Locked, "This entry is already resolved.");

        var now = UtcNow;
        if (!await _history.ResolveAsync(item.Id!, actor.Name, now))
            return RecordResult<MedicalHistoryItem>.Fail(RecordOutcome.Locked, "This entry is already resolved.");

        item.Status = HistoryItemStatus.Resolved;
        item.ResolvedAt = now;
        item.ResolvedByName = actor.Name;
        return RecordResult<MedicalHistoryItem>.Ok(item);
    }

    // ---------------------------------------------------------------- rules and helpers

    private static string? ValidateEncounter(EncounterInput input, DateTime nowUtc)
    {
        if (input.VisitDateUtc > nowUtc + FutureTolerance)
            return "The visit date cannot be in the future.";
        if (input.VisitDateUtc.Year < 1900)
            return "The visit date is not valid.";
        if (string.IsNullOrWhiteSpace(input.ChiefComplaint))
            return "Enter the chief complaint.";
        if (string.IsNullOrWhiteSpace(input.Notes))
            return "Enter the clinical notes.";
        if (!ClinicalCodes.IsValidIcd10(input.DiagnosisCode))
            return "Enter a valid ICD-10 diagnosis code, for example J06.9.";
        if (string.IsNullOrWhiteSpace(input.DiagnosisDescription))
            return "Enter the diagnosis description.";

        var v = input.Vitals;
        if (v.SystolicBp.HasValue != v.DiastolicBp.HasValue)
            return "Enter both systolic and diastolic blood pressure, or neither.";
        if (v.SystolicBp.HasValue && v.SystolicBp <= v.DiastolicBp)
            return "Systolic blood pressure must be higher than diastolic.";

        return ValidateVitalRanges(v);
    }

    /// <summary>Same limits as the visit form, so they hold for every caller and not only for the web page.</summary>
    private static string? ValidateVitalRanges(VitalSigns v)
    {
        // Written as "not inside the range" so NaN is refused too; an empty value is always allowed.
        static bool Outside(double? value, double min, double max) =>
            value.HasValue && !(value.Value >= min && value.Value <= max);

        if (Outside(v.TemperatureC, 30, 45))
            return "Temperature must be between 30 and 45 °C.";
        if (Outside(v.PulseBpm, 20, 250))
            return "Pulse must be between 20 and 250 bpm.";
        if (Outside(v.SystolicBp, 50, 260))
            return "Systolic pressure must be between 50 and 260 mmHg.";
        if (Outside(v.DiastolicBp, 30, 160))
            return "Diastolic pressure must be between 30 and 160 mmHg.";
        if (Outside(v.RespiratoryRate, 5, 60))
            return "Respiratory rate must be between 5 and 60 per minute.";
        if (Outside(v.SpO2, 50, 100))
            return "SpO₂ must be between 50 and 100 %.";
        if (Outside(v.WeightKg, 0.5, 400))
            return "Weight must be between 0.5 and 400 kg.";
        if (Outside(v.HeightCm, 30, 250))
            return "Height must be between 30 and 250 cm.";

        return null;
    }

    private string? ValidateHistoryItem(HistoryItemInput input, DateTime nowUtc)
    {
        if (string.IsNullOrWhiteSpace(input.Description))
            return "Enter a description.";
        if (input.Type == HistoryItemType.Allergy && input.Severity is null)
            return "Choose the severity of the allergy.";
        // The onset is a calendar date at the clinic, so compare it with the clinic's "today"
        // (which can already be "tomorrow" in UTC terms).
        if (input.OnsetDateUtc.HasValue && input.OnsetDateUtc.Value.Date > _clinicTime.ToLocal(nowUtc).Date)
            return "The date cannot be in the future.";
        return null;
    }

    private static void ApplyEncounterInput(Encounter encounter, EncounterInput input)
    {
        encounter.VisitDate = DateTime.SpecifyKind(input.VisitDateUtc, DateTimeKind.Utc);
        encounter.ChiefComplaint = input.ChiefComplaint.Trim();
        encounter.Notes = input.Notes.Trim();
        encounter.Vitals = input.Vitals;
        encounter.DiagnosisCode = ClinicalCodes.NormalizeIcd10(input.DiagnosisCode);
        encounter.DiagnosisDescription = input.DiagnosisDescription.Trim();
    }

    private static void ApplyHistoryInput(MedicalHistoryItem item, HistoryItemInput input)
    {
        var isAllergy = input.Type == HistoryItemType.Allergy;
        item.Description = input.Description.Trim();
        item.NormalizedDescription = MedicalHistoryItem.Normalize(input.Description);
        item.Severity = isAllergy ? input.Severity : null;
        item.Reaction = isAllergy && !string.IsNullOrWhiteSpace(input.Reaction) ? input.Reaction.Trim() : null;
        item.OnsetDate = input.OnsetDateUtc.HasValue
            ? DateTime.SpecifyKind(input.OnsetDateUtc.Value.Date, DateTimeKind.Utc)
            : (DateTime?)null;
        item.Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();
    }

    private static IReadOnlyList<TimelineEntry> BuildTimeline(
        IEnumerable<Encounter> encounters, IEnumerable<MedicalHistoryItem> history)
    {
        var visits = encounters.Select(e => new TimelineEntry(
            e.VisitDate,
            TimelineKind.Visit,
            $"Visit: {e.DiagnosisDescription} ({e.DiagnosisCode})",
            e.ChiefComplaint,
            e.DoctorName,
            e.Id,
            false));

        var entries = history.Select(h => new TimelineEntry(
            h.OnsetDate ?? h.CreatedAt,
            h.Type switch
            {
                HistoryItemType.Allergy => TimelineKind.Allergy,
                HistoryItemType.ChronicCondition => TimelineKind.ChronicCondition,
                _ => TimelineKind.Surgery
            },
            h.Type == HistoryItemType.Allergy && h.Severity.HasValue
                ? $"{h.Description} ({h.Severity} allergy)"
                : h.Description,
            h.Type == HistoryItemType.Allergy ? h.Reaction : h.Notes,
            h.RecordedByName,
            null,
            h.Status == HistoryItemStatus.Resolved));

        return visits.Concat(entries).OrderByDescending(t => t.DateUtc).ToList();
    }

    private static string DuplicateMessage(HistoryItemInput input) =>
        $"This patient already has an active {Describe(input.Type)} entry for \"{input.Description.Trim()}\".";

    public static string Describe(HistoryItemType type) => type switch
    {
        HistoryItemType.Allergy => "allergy",
        HistoryItemType.ChronicCondition => "chronic condition",
        HistoryItemType.Surgery => "surgery",
        _ => type.ToString()
    };

    private static bool IsObjectId(string? id) => !string.IsNullOrWhiteSpace(id) && ObjectId.TryParse(id, out _);
}
