using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;

namespace MediTrack.Web.Services;

/// <summary>One doctor on the patient's access page. Basis is None when the patient revoked access.</summary>
public record DoctorAccess(string DoctorId, string DoctorName, AccessBasis Basis, DateTime? DecidedAt);

public record DoctorChoice(string Id, string Name);

public record AccessOverview(IReadOnlyList<DoctorAccess> Doctors, IReadOnlyList<DoctorChoice> CanBeGranted,
    IReadOnlyList<AccessLog> Log, int Page, bool HasMore);

/// <summary>F12 – Record Access Consent &amp; Audit Log.</summary>
public interface IRecordAccessService
{
    /// <summary>The patient's own doctors and one page (from 1) of the log about their record.</summary>
    Task<RecordResult<AccessOverview>> GetOverviewAsync(RecordActor actor, int page);

    /// <summary>The patient grants or revokes one doctor's access. Returns the doctor's name.</summary>
    Task<RecordResult<string>> DecideAsync(RecordActor actor, string doctorId, ConsentStatus decision);

    /// <summary>The patient's name for the emergency form; no clinical data.</summary>
    Task<RecordResult<string>> GetEmergencyPatientAsync(RecordActor actor, string patientId);

    /// <summary>Opens the record to this doctor for one hour, logs the reason and tells the patient.</summary>
    Task<RecordResult<string>> RequestEmergencyAsync(RecordActor actor, string patientId, string? reason);
}

/// <summary>
/// F12 business rules for deciding about access (ConsentRecordAccessPolicy applies them):
///  - patients decide only about their own record, and see only their own log;
///  - access can be granted to an active, Approved doctor, and revoked from any doctor at any time;
///  - only an active, Approved doctor can request emergency access, with a written reason of 10 to 500 characters;
///  - the request itself is the log entry, so emergency access without a logged reason cannot exist.
/// </summary>
public sealed class RecordAccessService : IRecordAccessService
{
    public const int LogPageSize = 50;
    public const int MinReasonLength = 10;
    public const int MaxReasonLength = 500;
    private const int MaxPage = 10_000;

    private readonly IRecordAccessRepository _access;
    private readonly IAppointmentRepository _appointments;
    private readonly IUserRepository _users;
    private readonly IDoctorProfileRepository _doctors;
    private readonly INotificationService _notifications;
    private readonly TimeProvider _time;
    private readonly ILogger<RecordAccessService> _logger;

    public RecordAccessService(IRecordAccessRepository access, IAppointmentRepository appointments, IUserRepository users,
        IDoctorProfileRepository doctors, INotificationService notifications, TimeProvider time, ILogger<RecordAccessService> logger)
    {
        _access = access;
        _appointments = appointments;
        _users = users;
        _doctors = doctors;
        _notifications = notifications;
        _time = time;
        _logger = logger;
    }

    private DateTime UtcNow => _time.GetUtcNow().UtcDateTime;

    public async Task<RecordResult<AccessOverview>> GetOverviewAsync(RecordActor actor, int page)
    {
        if (actor.Role != Role.Patient)
            return Fail<AccessOverview>(RecordOutcome.AccessDenied, "Only patients can manage access to their record.");

        var decided = (await _access.GetConsentsAsync(actor.Id)).Select(c => new DoctorAccess(c.DoctorId, c.DoctorName,
            c.Status == ConsentStatus.Granted ? AccessBasis.Consent : AccessBasis.None, c.DecidedAt)).ToList();
        var byAppointment = (await _appointments.GetForPatientAsync(actor.Id))
            .Where(a => ConsentRecordAccessPolicy.GivesAccess(a.Status))
            .DistinctBy(a => a.DoctorId)
            .Where(a => decided.All(d => d.DoctorId != a.DoctorId))
            .Select(a => new DoctorAccess(a.DoctorId, a.DoctorName, AccessBasis.Appointment, null));
        var doctors = decided.Concat(byAppointment).OrderBy(d => d.DoctorName, StringComparer.OrdinalIgnoreCase).ToList();

        var approved = await _doctors.GetByVerificationStatusAsync(DoctorVerificationStatus.Approved);
        var choices = (await _users.GetByIdsAsync(approved.Select(p => p.Id!)))
            .Where(u => u.IsActive && u.Role == Role.Doctor && doctors.All(d => d.DoctorId != u.Id))
            .OrderBy(u => u.Name, StringComparer.OrdinalIgnoreCase)
            .Select(u => new DoctorChoice(u.Id!, u.Name)).ToList();

        page = Math.Clamp(page, 1, MaxPage);
        var log = await _access.GetLogAsync(actor.Id, (page - 1) * LogPageSize, LogPageSize + 1);   // one extra: is there a next page?
        return RecordResult<AccessOverview>.Ok(new AccessOverview(doctors, choices, log.Take(LogPageSize).ToList(), page, log.Count > LogPageSize));
    }

    public async Task<RecordResult<string>> DecideAsync(RecordActor actor, string doctorId, ConsentStatus decision)
    {
        if (actor.Role != Role.Patient)
            return Fail<string>(RecordOutcome.AccessDenied, "Only patients can manage access to their record.");

        var doctor = IsObjectId(doctorId) ? await _users.GetByIdAsync(doctorId) : null;
        if (doctor is null || doctor.Role != Role.Doctor)
            return Fail<string>(RecordOutcome.NotFound, "Doctor not found.");
        if (decision == ConsentStatus.Granted && !await IsApprovedAsync(doctor))
            return Fail<string>(RecordOutcome.Invalid, "Access can be granted only to an active, verified doctor.");

        await _access.SetConsentAsync(actor.Id, doctorId, doctor.Name, decision, UtcNow);
        return RecordResult<string>.Ok(doctor.Name);
    }

    public async Task<RecordResult<string>> GetEmergencyPatientAsync(RecordActor actor, string patientId)
    {
        if (actor.Role != Role.Doctor)
            return Fail<string>(RecordOutcome.AccessDenied, "Only doctors can request emergency access.");
        var doctor = await _users.GetByIdAsync(actor.Id);
        if (doctor is null || !await IsApprovedAsync(doctor))
            return Fail<string>(RecordOutcome.AccessDenied, "Only active, verified doctors can request emergency access.");

        var patient = IsObjectId(patientId) ? await _users.GetByIdAsync(patientId) : null;
        return patient is null || patient.Role != Role.Patient
            ? Fail<string>(RecordOutcome.NotFound, "Patient not found.")
            : RecordResult<string>.Ok(patient.Name);
    }

    public async Task<RecordResult<string>> RequestEmergencyAsync(RecordActor actor, string patientId, string? reason)
    {
        var patient = await GetEmergencyPatientAsync(actor, patientId);
        if (!patient.Succeeded) return patient;

        var text = reason?.Trim() ?? string.Empty;
        if (text.Length is < MinReasonLength or > MaxReasonLength)
            return Fail<string>(RecordOutcome.Invalid, $"Describe the emergency in {MinReasonLength} to {MaxReasonLength} characters.");

        await _access.AddLogAsync(new AccessLog
        {
            PatientId = patientId, ActorId = actor.Id, ActorName = actor.Name, ActorRole = actor.Role,
            Area = RecordArea.EmergencyRequest, Allowed = true, Basis = AccessBasis.Emergency, Reason = text, At = UtcNow
        });

        try
        {
            await _notifications.SendAsync(patientId, NotificationCategory.MedicalRecord, "Emergency access to your record",
                $"{actor.Name} opened your health record in an emergency. The reason is in your access log.", "/RecordAccess");
        }
        catch (Exception ex)
        {
            // The request is already logged, and the patient sees it there.
            _logger.LogError(ex, "Could not notify patient {PatientId} about emergency access.", patientId);
        }
        return patient;
    }

    private async Task<bool> IsApprovedAsync(User doctor) =>
        doctor.IsActive && (await _doctors.GetByUserIdAsync(doctor.Id!))?.VerificationStatus == DoctorVerificationStatus.Approved;

    private static bool IsObjectId(string? id) => ObjectId.TryParse(id, out _);

    private static RecordResult<T> Fail<T>(RecordOutcome outcome, string message) => RecordResult<T>.Fail(outcome, message);
}
