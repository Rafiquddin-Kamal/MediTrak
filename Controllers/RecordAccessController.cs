using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediTrack.Web.Controllers;

/// <summary>F12 – the patient's consent page and access log, and the doctor's emergency form. Rules are in IRecordAccessService.</summary>
[Authorize]
public sealed class RecordAccessController : Controller
{
    private readonly IRecordAccessService _access;
    private readonly ClinicTime _clinicTime;

    public RecordAccessController(IRecordAccessService access, ClinicTime clinicTime)
    {
        _access = access;
        _clinicTime = clinicTime;
    }

    // GET /RecordAccess?logPage=1 – always the signed-in patient's own log; no id is taken from the request.
    [HttpGet, Authorize(Roles = "Patient")]
    public async Task<IActionResult> Index(int logPage = 1)
    {
        var result = await _access.GetOverviewAsync(User.ToRecordActor(), logPage);
        if (!result.Succeeded) return Problem(result);
        var overview = result.Value!;
        return View(new RecordAccessViewModel
        {
            Doctors = overview.Doctors.Select(d => new DoctorAccessRow(d.DoctorId, d.DoctorName, d.Basis != AccessBasis.None, d.Basis switch
            {
                AccessBasis.Appointment => "Has an appointment with you",
                AccessBasis.Consent => $"You gave access on {_clinicTime.FormatDate(d.DecidedAt!.Value)}",
                _ => $"You removed access on {_clinicTime.FormatDate(d.DecidedAt!.Value)}"
            })).ToList(),
            CanBeGranted = overview.CanBeGranted,
            Log = overview.Log.Select(ToRow).ToList(),
            Page = overview.Page,
            HasMore = overview.HasMore
        });
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Patient")]
    public Task<IActionResult> Grant(string doctorId) => DecideAsync(doctorId, ConsentStatus.Granted, "can now open your health record");

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Patient")]
    public Task<IActionResult> Revoke(string doctorId) => DecideAsync(doctorId, ConsentStatus.Revoked, "can no longer open your health record");

    private async Task<IActionResult> DecideAsync(string doctorId, ConsentStatus decision, string done)
    {
        var result = await _access.DecideAsync(User.ToRecordActor(), doctorId, decision);
        if (result.Outcome == RecordOutcome.AccessDenied) return Problem(result);
        TempData[result.Succeeded ? "StatusMessage" : "ErrorMessage"] = result.Succeeded ? $"{result.Value} {done}." : result.Message;
        return RedirectToAction(nameof(Index));
    }

    // GET /RecordAccess/Emergency?patientId=...
    [HttpGet, Authorize(Roles = "Doctor")]
    public Task<IActionResult> Emergency(string patientId) => ShowEmergencyAsync(new EmergencyAccessViewModel { PatientId = patientId });

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Doctor")]
    public async Task<IActionResult> Emergency(EmergencyAccessViewModel model)
    {
        if (!ModelState.IsValid) return await ShowEmergencyAsync(model);

        var result = await _access.RequestEmergencyAsync(User.ToRecordActor(), model.PatientId, model.Reason);
        if (result.Outcome == RecordOutcome.Invalid)
        {
            ModelState.AddModelError(nameof(model.Reason), result.Message!);
            return await ShowEmergencyAsync(model);
        }
        if (!result.Succeeded) return Problem(result);

        TempData["StatusMessage"] = "Emergency access is open for 1 hour. The patient has been told, and your reason is in their access log.";
        return RedirectToAction("Record", "HealthRecord", new { id = model.PatientId });
    }

    private async Task<IActionResult> ShowEmergencyAsync(EmergencyAccessViewModel model)
    {
        var patient = await _access.GetEmergencyPatientAsync(User.ToRecordActor(), model.PatientId);
        if (!patient.Succeeded) return Problem(patient);
        model.PatientName = patient.Value!;
        return View("Emergency", model);
    }

    private AccessLogRow ToRow(AccessLog l) => new(
        _clinicTime.Format(l.At),
        // Another patient who tried a wrong link is not named: their identity is private too.
        l.ActorRole == Role.Patient ? "Another patient" : l.ActorName,
        l.Area switch
        {
            RecordArea.HealthRecord => "Health record",
            RecordArea.HistoryEntry => "Medical history entry",
            RecordArea.LabReport => "Lab results",
            RecordArea.EmergencyRequest => "Emergency access",
            _ => l.Area.ToString()
        },
        l.Allowed,
        l.Reason ?? l.Basis switch
        {
            AccessBasis.Consent => "You gave access",
            AccessBasis.Appointment => "Appointment with you",
            AccessBasis.Emergency => "Emergency",
            _ => "No access"
        });

    private IActionResult Problem<T>(RecordResult<T> result)
    {
        Response.StatusCode = result.Outcome switch
        {
            RecordOutcome.NotFound => StatusCodes.Status404NotFound,
            RecordOutcome.AccessDenied => StatusCodes.Status403Forbidden,
            _ => StatusCodes.Status400BadRequest
        };
        return View("RecordProblem", result.Message);
    }
}
