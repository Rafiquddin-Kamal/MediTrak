using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediTrack.Web.Controllers;

/// <summary>
/// F8 – Patient Health Record &amp; Medical History.
/// Thin controller: checks the role and form input, calls IHealthRecordService (which owns every rule),
/// and maps the result to ViewModels. No database access and no business rules here.
/// </summary>
[Authorize(Roles = "Doctor,Patient")]
public class HealthRecordController : Controller
{
    private readonly IHealthRecordService _records;
    private readonly ClinicTime _clinicTime;
    private readonly TimeProvider _time;

    public HealthRecordController(IHealthRecordService records, ClinicTime clinicTime, TimeProvider time)
    {
        _records = records;
        _clinicTime = clinicTime;
        _time = time;
    }

    private DateTime UtcNow => _time.GetUtcNow().UtcDateTime;

    // GET /HealthRecord – patients go to their own record, doctors to the patient search.
    [HttpGet]
    public IActionResult Index()
    {
        var actor = User.ToRecordActor();
        return actor.Role == Role.Patient
            ? RedirectToAction(nameof(Record), new { id = actor.Id })
            : RedirectToAction(nameof(Patients));
    }

    // GET /HealthRecord/Patients?query=...
    [HttpGet]
    [Authorize(Roles = "Doctor")]
    public async Task<IActionResult> Patients(string? query)
    {
        var result = await _records.SearchPatientsAsync(User.ToRecordActor(), query);
        if (!result.Succeeded)
            return ShowProblem(result);

        var model = new PatientSearchViewModel
        {
            Query = query,
            Results = result.Value!.Select(p => new PatientListItem(p.Id!, p.Name, p.Email)).ToList()
        };
        return View(model);
    }

    // GET /HealthRecord/Record/{id} – id is the patient's user id.
    [HttpGet]
    public async Task<IActionResult> Record(string id)
    {
        var actor = User.ToRecordActor();
        var result = await _records.GetRecordAsync(actor, id);
        if (result.Outcome == RecordOutcome.AccessDenied && actor.Role == Role.Doctor)
            ViewData["EmergencyPatientId"] = id;   // F12: offers the emergency form
        if (!result.Succeeded)
            return ShowProblem(result);

        return View(BuildRecordViewModel(result.Value!, actor));
    }

    // ------------------------------------------------------------------ visits

    // GET /HealthRecord/Visit/{id}
    [HttpGet]
    public async Task<IActionResult> Visit(string id)
    {
        var actor = User.ToRecordActor();
        var result = await _records.GetEncounterAsync(actor, id);
        if (!result.Succeeded)
            return ShowProblem(result);

        var encounter = result.Value!;
        var patient = await _records.GetPatientAsync(actor, encounter.PatientId);
        var now = UtcNow;

        string? blockedReason = null;
        if (actor.Role == Role.Doctor)
        {
            if (encounter.DoctorId != actor.Id)
                blockedReason = $"Only {encounter.DoctorName}, the treating doctor, can edit this record.";
            else if (encounter.IsLocked(now))
                blockedReason = $"Locked since {_clinicTime.Format(encounter.EditableUntil)} (records can be edited for 24 hours).";
        }

        var model = new EncounterDetailsViewModel
        {
            Id = encounter.Id!,
            PatientId = encounter.PatientId,
            PatientName = patient.Value?.Name ?? "Patient",
            VisitDate = _clinicTime.Format(encounter.VisitDate),
            DoctorName = encounter.DoctorName,
            ChiefComplaint = encounter.ChiefComplaint,
            Notes = encounter.Notes,
            DiagnosisCode = encounter.DiagnosisCode,
            DiagnosisDescription = encounter.DiagnosisDescription,
            Vitals = encounter.Vitals,
            CreatedAt = _clinicTime.Format(encounter.CreatedAt),
            UpdatedAt = encounter.UpdatedAt.HasValue ? _clinicTime.Format(encounter.UpdatedAt.Value) : null,
            EditableUntil = _clinicTime.Format(encounter.EditableUntil),
            IsLocked = encounter.IsLocked(now),
            CanEdit = actor.Role == Role.Doctor && encounter.CanBeEditedBy(actor.Id, now),
            EditBlockedReason = blockedReason
        };
        return View(model);
    }

    // GET /HealthRecord/NewVisit?patientId=...
    [HttpGet]
    [Authorize(Roles = "Doctor")]
    public async Task<IActionResult> NewVisit(string patientId)
    {
        var patient = await _records.GetPatientAsync(User.ToRecordActor(), patientId);
        if (!patient.Succeeded)
            return ShowProblem(patient);

        var now = _clinicTime.NowLocal;
        var model = new EncounterFormViewModel
        {
            PatientId = patientId,
            PatientName = patient.Value!.Name,
            VisitDate = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0)
        };
        return View("VisitForm", model);
    }

    // POST /HealthRecord/NewVisit
    [HttpPost]
    [Authorize(Roles = "Doctor")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> NewVisit(EncounterFormViewModel model)
    {
        var actor = User.ToRecordActor();
        model.Id = null;

        if (!ModelState.IsValid)
            return await RedisplayVisitForm(actor, model);

        var result = await _records.CreateEncounterAsync(actor, model.PatientId, ToEncounterInput(model));
        if (result.Outcome == RecordOutcome.Invalid)
        {
            ModelState.AddModelError(string.Empty, result.Message!);
            return await RedisplayVisitForm(actor, model);
        }
        if (!result.Succeeded)
            return ShowProblem(result);

        TempData["StatusMessage"] =
            $"Visit recorded. You can correct it until {_clinicTime.Format(result.Value!.EditableUntil)}.";
        return RedirectToAction(nameof(Visit), new { id = result.Value!.Id });
    }

    // GET /HealthRecord/EditVisit/{id}
    [HttpGet]
    [Authorize(Roles = "Doctor")]
    public async Task<IActionResult> EditVisit(string id)
    {
        var actor = User.ToRecordActor();
        var result = await _records.GetEncounterAsync(actor, id);
        if (!result.Succeeded)
            return ShowProblem(result);

        var e = result.Value!;
        if (!e.CanBeEditedBy(actor.Id, UtcNow))
        {
            TempData["StatusMessage"] = e.DoctorId != actor.Id
                ? $"Only {e.DoctorName}, the treating doctor, can edit this visit record."
                : "This visit record is locked: records can only be edited within 24 hours of being created.";
            return RedirectToAction(nameof(Visit), new { id });
        }

        var patient = await _records.GetPatientAsync(actor, e.PatientId);
        var model = new EncounterFormViewModel
        {
            Id = e.Id,
            PatientId = e.PatientId,
            PatientName = patient.Value?.Name ?? "Patient",
            VisitDate = _clinicTime.ToLocal(e.VisitDate),
            ChiefComplaint = e.ChiefComplaint,
            Notes = e.Notes,
            TemperatureC = e.Vitals.TemperatureC,
            PulseBpm = e.Vitals.PulseBpm,
            SystolicBp = e.Vitals.SystolicBp,
            DiastolicBp = e.Vitals.DiastolicBp,
            RespiratoryRate = e.Vitals.RespiratoryRate,
            SpO2 = e.Vitals.SpO2,
            WeightKg = e.Vitals.WeightKg,
            HeightCm = e.Vitals.HeightCm,
            DiagnosisCode = e.DiagnosisCode,
            DiagnosisDescription = e.DiagnosisDescription,
            EditableUntil = _clinicTime.Format(e.EditableUntil)
        };
        return View("VisitForm", model);
    }

    // POST /HealthRecord/EditVisit/{id}
    [HttpPost]
    [Authorize(Roles = "Doctor")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditVisit(string id, EncounterFormViewModel model)
    {
        var actor = User.ToRecordActor();
        model.Id = id;

        if (!ModelState.IsValid)
            return await RedisplayVisitForm(actor, model);

        var result = await _records.UpdateEncounterAsync(actor, id, ToEncounterInput(model));
        switch (result.Outcome)
        {
            case RecordOutcome.Success:
                TempData["StatusMessage"] = "Visit record updated.";
                return RedirectToAction(nameof(Visit), new { id });

            case RecordOutcome.Invalid:
                ModelState.AddModelError(string.Empty, result.Message!);
                return await RedisplayVisitForm(actor, model);

            case RecordOutcome.Locked:
            case RecordOutcome.NotTreatingDoctor:
                TempData["StatusMessage"] = result.Message;
                return RedirectToAction(nameof(Visit), new { id });

            default:
                return ShowProblem(result);
        }
    }

    // ------------------------------------------------------------------ medical history

    // GET /HealthRecord/AddHistory?patientId=...&type=Allergy
    [HttpGet]
    [Authorize(Roles = "Doctor")]
    public async Task<IActionResult> AddHistory(string patientId, HistoryItemType type = HistoryItemType.Allergy)
    {
        var patient = await _records.GetPatientAsync(User.ToRecordActor(), patientId);
        if (!patient.Succeeded)
            return ShowProblem(patient);

        return View("HistoryForm", new HistoryItemFormViewModel
        {
            PatientId = patientId,
            PatientName = patient.Value!.Name,
            Type = type
        });
    }

    // POST /HealthRecord/AddHistory
    [HttpPost]
    [Authorize(Roles = "Doctor")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddHistory(HistoryItemFormViewModel model)
    {
        var actor = User.ToRecordActor();
        model.Id = null;

        if (!ModelState.IsValid)
            return await RedisplayHistoryForm(actor, model);

        var result = await _records.AddHistoryItemAsync(actor, model.PatientId, ToHistoryInput(model));
        if (result.Outcome is RecordOutcome.Invalid or RecordOutcome.Duplicate)
        {
            ModelState.AddModelError(string.Empty, result.Message!);
            return await RedisplayHistoryForm(actor, model);
        }
        if (!result.Succeeded)
            return ShowProblem(result);

        TempData["StatusMessage"] = $"{Capitalize(HealthRecordService.Describe(model.Type))} \"{result.Value!.Description}\" added.";
        return RedirectToRecord(model.PatientId, "history");
    }

    // GET /HealthRecord/EditHistory/{id}
    [HttpGet]
    [Authorize(Roles = "Doctor")]
    public async Task<IActionResult> EditHistory(string id)
    {
        var actor = User.ToRecordActor();
        var result = await _records.GetHistoryItemAsync(actor, id);
        if (!result.Succeeded)
            return ShowProblem(result);

        var item = result.Value!;
        if (!item.CanBeEditedBy(actor.Id, UtcNow))
        {
            TempData["StatusMessage"] = item.RecordedByDoctorId != actor.Id
                ? $"Only {item.RecordedByName}, who recorded this entry, can edit it."
                : "This entry is locked: history entries can only be corrected within 24 hours. Add a new entry instead.";
            return RedirectToRecord(item.PatientId, "history");
        }

        var patient = await _records.GetPatientAsync(actor, item.PatientId);
        return View("HistoryForm", new HistoryItemFormViewModel
        {
            Id = item.Id,
            PatientId = item.PatientId,
            PatientName = patient.Value?.Name ?? "Patient",
            Type = item.Type,
            Description = item.Description,
            Severity = item.Severity,
            Reaction = item.Reaction,
            OnsetDate = item.OnsetDate,
            Notes = item.Notes,
            EditableUntil = _clinicTime.Format(item.EditableUntil)
        });
    }

    // POST /HealthRecord/EditHistory/{id}
    [HttpPost]
    [Authorize(Roles = "Doctor")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditHistory(string id, HistoryItemFormViewModel model)
    {
        var actor = User.ToRecordActor();
        model.Id = id;

        if (!ModelState.IsValid)
            return await RedisplayHistoryForm(actor, model);

        var result = await _records.UpdateHistoryItemAsync(actor, id, ToHistoryInput(model));
        switch (result.Outcome)
        {
            case RecordOutcome.Success:
                TempData["StatusMessage"] = $"\"{result.Value!.Description}\" updated.";
                return RedirectToRecord(result.Value.PatientId, "history");

            case RecordOutcome.Invalid:
            case RecordOutcome.Duplicate:
                ModelState.AddModelError(string.Empty, result.Message!);
                return await RedisplayHistoryForm(actor, model);

            case RecordOutcome.Locked:
            case RecordOutcome.NotTreatingDoctor:
                TempData["StatusMessage"] = result.Message;
                return RedirectToRecord(model.PatientId, "history");

            default:
                return ShowProblem(result);
        }
    }

    // POST /HealthRecord/ResolveHistory/{id}
    [HttpPost]
    [Authorize(Roles = "Doctor")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResolveHistory(string id, string patientId)
    {
        var result = await _records.ResolveHistoryItemAsync(User.ToRecordActor(), id);
        switch (result.Outcome)
        {
            case RecordOutcome.Success:
                TempData["StatusMessage"] = $"\"{result.Value!.Description}\" marked as resolved.";
                return RedirectToRecord(result.Value.PatientId, "history");

            case RecordOutcome.Locked:
                TempData["StatusMessage"] = result.Message;
                return RedirectToRecord(patientId, "history");

            default:
                return ShowProblem(result);
        }
    }

    // ------------------------------------------------------------------ helpers

    private PatientRecordViewModel BuildRecordViewModel(PatientRecord record, RecordActor actor)
    {
        var now = UtcNow;
        var isDoctor = actor.Role == Role.Doctor;

        HistoryRow ToRow(MedicalHistoryItem h) => new(
            h.Id!,
            h.Description,
            h.Severity?.ToString(),
            h.Reaction,
            h.OnsetDate.HasValue ? h.OnsetDate.Value.ToString("dd MMM yyyy") : null,
            h.Notes,
            h.Status.ToString(),
            h.Status == HistoryItemStatus.Resolved,
            h.RecordedByName,
            _clinicTime.FormatDate(h.CreatedAt),
            h.ResolvedAt.HasValue ? $"Resolved {_clinicTime.FormatDate(h.ResolvedAt.Value)} by {h.ResolvedByName}" : null,
            isDoctor && h.CanBeEditedBy(actor.Id, now),
            isDoctor && h.Status == HistoryItemStatus.Active);

        List<HistoryRow> Rows(HistoryItemType type) => record.History
            .Where(h => h.Type == type)
            .OrderBy(h => h.Status)            // active first
            .ThenByDescending(h => h.OnsetDate ?? h.CreatedAt)
            .Select(ToRow)
            .ToList();

        return new PatientRecordViewModel
        {
            PatientId = record.Patient.Id!,
            PatientName = record.Patient.Name,
            PatientEmail = record.Patient.Email,
            CanWrite = isDoctor,
            IsOwnRecord = actor.Id == record.Patient.Id,
            ActiveAllergies = record.ActiveAllergies
                .Select(a => new AllergyBadge(a.Description, a.Severity?.ToString() ?? "Unknown", a.Reaction))
                .ToList(),
            Timeline = record.Timeline.Select(t => new TimelineRow(
                t.Kind == TimelineKind.Visit ? _clinicTime.Format(t.DateUtc) : t.DateUtc.ToString("dd MMM yyyy"),
                t.Kind switch
                {
                    TimelineKind.Visit => "Visit",
                    TimelineKind.Allergy => "Allergy",
                    TimelineKind.ChronicCondition => "Chronic condition",
                    _ => "Surgery"
                },
                t.Title,
                t.Detail,
                t.RecordedBy,
                t.EncounterId,
                t.IsResolved)).ToList(),
            Encounters = record.Encounters.Select(e => new EncounterRow(
                e.Id!,
                _clinicTime.Format(e.VisitDate),
                e.DoctorName,
                e.ChiefComplaint,
                $"{e.DiagnosisDescription} ({e.DiagnosisCode})",
                isDoctor && e.CanBeEditedBy(actor.Id, now),
                e.IsLocked(now),
                _clinicTime.Format(e.EditableUntil))).ToList(),
            Allergies = Rows(HistoryItemType.Allergy),
            ChronicConditions = Rows(HistoryItemType.ChronicCondition),
            Surgeries = Rows(HistoryItemType.Surgery)
        };
    }

    private EncounterInput ToEncounterInput(EncounterFormViewModel m) => new(
        _clinicTime.ToUtc(m.VisitDate!.Value),
        m.ChiefComplaint,
        m.Notes,
        new VitalSigns
        {
            TemperatureC = m.TemperatureC,
            PulseBpm = m.PulseBpm,
            SystolicBp = m.SystolicBp,
            DiastolicBp = m.DiastolicBp,
            RespiratoryRate = m.RespiratoryRate,
            SpO2 = m.SpO2,
            WeightKg = m.WeightKg,
            HeightCm = m.HeightCm
        },
        m.DiagnosisCode,
        m.DiagnosisDescription);

    private static HistoryItemInput ToHistoryInput(HistoryItemFormViewModel m) => new(
        m.Type,
        m.Description,
        m.Severity,
        m.Reaction,
        // A calendar date, not a moment in time: stored as that date at 00:00 UTC.
        m.OnsetDate.HasValue ? DateTime.SpecifyKind(m.OnsetDate.Value.Date, DateTimeKind.Utc) : (DateTime?)null,
        m.Notes);

    private async Task<IActionResult> RedisplayVisitForm(RecordActor actor, EncounterFormViewModel model)
    {
        var patient = await _records.GetPatientAsync(actor, model.PatientId);
        if (!patient.Succeeded)
            return ShowProblem(patient);

        model.PatientName = patient.Value!.Name;
        return View("VisitForm", model);
    }

    private async Task<IActionResult> RedisplayHistoryForm(RecordActor actor, HistoryItemFormViewModel model)
    {
        var patient = await _records.GetPatientAsync(actor, model.PatientId);
        if (!patient.Succeeded)
            return ShowProblem(patient);

        model.PatientName = patient.Value!.Name;
        return View("HistoryForm", model);
    }

    private IActionResult RedirectToRecord(string patientId, string? tab = null) =>
        RedirectToAction(nameof(Record), null, new { id = patientId }, tab);

    /// <summary>Shows a friendly page with the right HTTP status for NotFound / AccessDenied / other failures.</summary>
    private IActionResult ShowProblem<T>(RecordResult<T> result)
    {
        var (status, title) = result.Outcome switch
        {
            RecordOutcome.NotFound => (StatusCodes.Status404NotFound, "Not found"),
            RecordOutcome.AccessDenied => (StatusCodes.Status403Forbidden, "Access denied"),
            _ => (StatusCodes.Status400BadRequest, "Request could not be completed")
        };

        Response.StatusCode = status;
        ViewData["Title"] = title;
        return View("RecordProblem", result.Message ?? title);
    }

    private static string Capitalize(string text) =>
        string.IsNullOrEmpty(text) ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
