using MediTrack.Web.Models;

namespace MediTrack.Web.Services;

public enum RecordOutcome
{
    Success,
    NotFound,
    AccessDenied,
    /// <summary>Only the doctor who created the entry may change it.</summary>
    NotTreatingDoctor,
    /// <summary>The 24-hour edit window has closed, or the entry is resolved.</summary>
    Locked,
    Duplicate,
    Invalid
}

public sealed class RecordResult<T>
{
    public RecordOutcome Outcome { get; }
    public T? Value { get; }
    public string? Message { get; }
    public bool Succeeded => Outcome == RecordOutcome.Success;

    private RecordResult(RecordOutcome outcome, T? value, string? message)
    {
        Outcome = outcome;
        Value = value;
        Message = message;
    }

    public static RecordResult<T> Ok(T value) => new(RecordOutcome.Success, value, null);
    public static RecordResult<T> Fail(RecordOutcome outcome, string message) => new(outcome, default, message);
}

/// <summary>What a doctor enters for one visit. Times are UTC.</summary>
public record EncounterInput(
    DateTime VisitDateUtc,
    string ChiefComplaint,
    string Notes,
    VitalSigns Vitals,
    string DiagnosisCode,
    string DiagnosisDescription);

/// <summary>What a doctor enters for an allergy, chronic condition or surgery. Onset is a UTC date.</summary>
public record HistoryItemInput(
    HistoryItemType Type,
    string Description,
    AllergySeverity? Severity,
    string? Reaction,
    DateTime? OnsetDateUtc,
    string? Notes);

public enum TimelineKind
{
    Visit,
    Allergy,
    ChronicCondition,
    Surgery
}

/// <summary>One row of the combined medical timeline (visits and history entries, newest first).</summary>
public record TimelineEntry(
    DateTime DateUtc,
    TimelineKind Kind,
    string Title,
    string? Detail,
    string RecordedBy,
    string? EncounterId,
    bool IsResolved);

public record PatientRecord(
    User Patient,
    IReadOnlyList<Encounter> Encounters,
    IReadOnlyList<MedicalHistoryItem> History,
    IReadOnlyList<MedicalHistoryItem> ActiveAllergies,
    IReadOnlyList<TimelineEntry> Timeline);

/// <summary>F8 – Patient Health Record &amp; Medical History. Holds every business rule of the feature.</summary>
public interface IHealthRecordService
{
    Task<RecordResult<IReadOnlyList<User>>> SearchPatientsAsync(RecordActor actor, string? query);

    Task<RecordResult<PatientRecord>> GetRecordAsync(RecordActor actor, string patientId);

    Task<RecordResult<User>> GetPatientAsync(RecordActor actor, string patientId);

    Task<RecordResult<Encounter>> GetEncounterAsync(RecordActor actor, string encounterId);

    Task<RecordResult<Encounter>> CreateEncounterAsync(RecordActor actor, string patientId, EncounterInput input);

    Task<RecordResult<Encounter>> UpdateEncounterAsync(RecordActor actor, string encounterId, EncounterInput input);

    Task<RecordResult<MedicalHistoryItem>> GetHistoryItemAsync(RecordActor actor, string itemId);

    Task<RecordResult<MedicalHistoryItem>> AddHistoryItemAsync(RecordActor actor, string patientId, HistoryItemInput input);

    Task<RecordResult<MedicalHistoryItem>> UpdateHistoryItemAsync(RecordActor actor, string itemId, HistoryItemInput input);

    Task<RecordResult<MedicalHistoryItem>> ResolveHistoryItemAsync(RecordActor actor, string itemId);

    /// <summary>For F18 (drug interaction &amp; allergy alerts): the patient's active allergies. No access check – internal use.</summary>
    Task<IReadOnlyList<MedicalHistoryItem>> GetActiveAllergiesAsync(string patientId);
}
