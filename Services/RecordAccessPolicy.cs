using MediTrack.Web.Models;
using MediTrack.Web.Repositories;

namespace MediTrack.Web.Services;

/// <summary>The signed-in user acting on a health record, built from the login cookie's claims.</summary>
public record RecordActor(string Id, string Name, Role Role);

/// <summary>Decides who may see a patient's health record, and logs every decision.</summary>
public interface IRecordAccessPolicy
{
    Task<bool> CanViewAsync(RecordActor actor, string patientId, RecordArea area);
}

/// <summary>
/// F12 business rules for opening a record:
///  - a patient can see only their own record;
///  - the patient's own decision about a doctor (granted or revoked) comes first;
///  - without a decision, a doctor has access if the patient has an appointment with them that was not
///    cancelled or missed;
///  - an emergency request gives a doctor access for one hour, even after a revocation. Revoking again ends it;
///  - receptionists, pharmacists and admins cannot see clinical records;
///  - every decision, allowed or refused, is logged first. If it cannot be logged, the record is not shown.
/// Access is checked again on every request, so a revocation works at once. Within one request the decision is
/// reused, so a page that checks twice adds one log entry. Must be registered as Scoped.
/// </summary>
public sealed class ConsentRecordAccessPolicy : IRecordAccessPolicy
{
    public static readonly TimeSpan EmergencyDuration = TimeSpan.FromHours(1);

    private readonly IRecordAccessRepository _access;
    private readonly IAppointmentRepository _appointments;
    private readonly TimeProvider _time;
    private readonly Dictionary<(string ActorId, string PatientId), bool> _decided = [];

    public ConsentRecordAccessPolicy(IRecordAccessRepository access, IAppointmentRepository appointments, TimeProvider time)
    {
        _access = access;
        _appointments = appointments;
        _time = time;
    }

    /// <summary>Which appointments give the doctor access while the patient has not decided anything.</summary>
    public static bool GivesAccess(AppointmentStatus status) =>
        status is not (AppointmentStatus.Cancelled or AppointmentStatus.NoShow);

    public async Task<bool> CanViewAsync(RecordActor actor, string patientId, RecordArea area)
    {
        if (_decided.TryGetValue((actor.Id, patientId), out var decided)) return decided;

        var now = _time.GetUtcNow().UtcDateTime;
        var basis = await FindBasisAsync(actor, patientId, now);
        var allowed = basis != AccessBasis.None;
        await _access.AddLogAsync(new AccessLog
        {
            PatientId = patientId, ActorId = actor.Id, ActorName = actor.Name, ActorRole = actor.Role,
            Area = area, Allowed = allowed, Basis = basis, At = now
        });
        return _decided[(actor.Id, patientId)] = allowed;
    }

    private async Task<AccessBasis> FindBasisAsync(RecordActor actor, string patientId, DateTime now)
    {
        if (actor.Role == Role.Patient) return actor.Id == patientId ? AccessBasis.OwnRecord : AccessBasis.None;
        if (actor.Role != Role.Doctor) return AccessBasis.None;

        var consent = await _access.GetConsentAsync(patientId, actor.Id);
        if (consent?.Status == ConsentStatus.Granted) return AccessBasis.Consent;
        if (consent is null && await _appointments.HasWithDoctorAsync(patientId, actor.Id)) return AccessBasis.Appointment;

        var emergency = await _access.GetLatestEmergencyAsync(patientId, actor.Id, now - EmergencyDuration);
        return emergency is not null && (consent is null || emergency.At > consent.DecidedAt)
            ? AccessBasis.Emergency
            : AccessBasis.None;
    }
}
