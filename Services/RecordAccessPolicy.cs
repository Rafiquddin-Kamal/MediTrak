using MediTrack.Web.Models;

namespace MediTrack.Web.Services;

/// <summary>The signed-in user acting on a health record, built from the login cookie's claims.</summary>
public record RecordActor(string Id, string Name, Role Role);

/// <summary>Decides who may see a patient's health record.</summary>
public interface IRecordAccessPolicy
{
    Task<bool> CanViewAsync(RecordActor actor, string patientId);
}

/// <summary>
/// Rules until F12 (Record Access Consent &amp; Audit Log) is built:
///  - a patient can see only their own record;
///  - a doctor can see any patient's record;
///  - receptionists, pharmacists and admins cannot see clinical records.
/// F12 replaces this class with one that also checks the patient's consent and writes the audit log,
/// without changing HealthRecordService.
/// </summary>
public class DefaultRecordAccessPolicy : IRecordAccessPolicy
{
    public Task<bool> CanViewAsync(RecordActor actor, string patientId) =>
        Task.FromResult(actor.Role switch
        {
            Role.Patient => actor.Id == patientId,
            Role.Doctor => true,
            _ => false
        });
}
