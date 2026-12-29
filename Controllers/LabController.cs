using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediTrack.Web.Controllers;

/// <summary>F9 – ordering lab tests, the reception worklist, result files and reviews. Rules are in ILabService.</summary>
[Authorize(Roles = "Doctor,Patient,Receptionist")]
public sealed class LabController : Controller
{
    private readonly ILabService _lab;
    private readonly ClinicTime _clinicTime;

    public LabController(ILabService lab, ClinicTime clinicTime)
    {
        _lab = lab;
        _clinicTime = clinicTime;
    }

    // GET /Lab – the right start page for each role
    [HttpGet]
    public IActionResult Index()
    {
        var actor = User.ToRecordActor();
        return actor.Role switch
        {
            Role.Patient => RedirectToAction(nameof(Patient), new { id = actor.Id }),
            Role.Doctor => RedirectToAction(nameof(Reviews)),
            _ => RedirectToAction(nameof(Worklist))
        };
    }

    // ---------------------------------------------------------------- doctor and patient

    [HttpGet, Authorize(Roles = "Doctor,Patient")]
    public async Task<IActionResult> Patient(string id)
    {
        var actor = User.ToRecordActor();
        var result = await _lab.GetForPatientAsync(actor, id);
        if (!result.Succeeded) return ShowProblem(result);
        return View("List", new LabListViewModel
        {
            PatientId = id, PatientName = result.Value!.PatientName, IsOwn = actor.Id == id, Orders = result.Value.Orders.Select(ToRow).ToList()
        });
    }

    [HttpGet, Authorize(Roles = "Doctor,Patient")]
    public Task<IActionResult> ForVisit(string encounterId) => ShowVisitAsync(encounterId, null, null);

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Doctor")]
    public async Task<IActionResult> Order(string encounterId, string? testName, string? instructions)
    {
        var result = await _lab.OrderAsync(User.ToRecordActor(), encounterId, testName, instructions);
        if (result.Succeeded)
        {
            TempData["StatusMessage"] = $"{result.Value!.TestName} ordered.";
            return RedirectToAction(nameof(ForVisit), new { encounterId });
        }
        if (result.Outcome is not (RecordOutcome.Invalid or RecordOutcome.Duplicate)) return ShowProblem(result);
        ModelState.AddModelError(string.Empty, result.Message!);
        return await ShowVisitAsync(encounterId, testName, instructions);
    }

    private async Task<IActionResult> ShowVisitAsync(string encounterId, string? testName, string? instructions)
    {
        var actor = User.ToRecordActor();
        var result = await _lab.GetForVisitAsync(actor, encounterId);
        if (!result.Succeeded) return ShowProblem(result);
        var (encounter, patientName, orders) = result.Value!;
        return View("List", new LabListViewModel
        {
            PatientId = encounter.PatientId, PatientName = patientName, IsOwn = actor.Id == encounter.PatientId, EncounterId = encounterId,
            VisitDate = _clinicTime.FormatDate(encounter.VisitDate), CanOrder = actor.Role == Role.Doctor && actor.Id == encounter.DoctorId,
            TestName = testName, Instructions = instructions, Orders = orders.Select(ToRow).ToList()
        });
    }

    [HttpGet, Authorize(Roles = "Doctor,Patient")]
    public Task<IActionResult> Details(string id) => ShowDetailsAsync(id, null);

    private async Task<IActionResult> ShowDetailsAsync(string id, string? comment)
    {
        var actor = User.ToRecordActor();
        var result = await _lab.GetAsync(actor, id);
        if (!result.Succeeded) return ShowProblem(result);
        var o = result.Value!;
        var steps = new List<LabStep>();
        if (o.Source == LabSource.Ordered)
        {
            steps.Add(new("Ordered", $"{_clinicTime.Format(o.CreatedAt)} by {o.DoctorName}"));
            steps.Add(new("Sample collected", o.CollectedAt is { } at ? $"{_clinicTime.Format(at)} by {o.CollectedByName}" : null));
        }
        steps.Add(new(o.Source == LabSource.Outside ? "Outside report uploaded" : "Result uploaded",
            o.File is { } file ? $"{_clinicTime.Format(file.UploadedAt)} by {file.UploadedByName}" : null));
        steps.Add(new("Reviewed", o.ReviewedAt is { } reviewed ? $"{_clinicTime.Format(reviewed)} by {o.DoctorName}" : null));
        return View("Details", new LabDetailsViewModel
        {
            Order = ToRow(o), PatientId = o.PatientId, EncounterId = o.EncounterId, Steps = steps,
            FileLabel = o.File is null ? null : $"{o.File.Name} ({Math.Max(1, o.File.Size / 1024)} KB)",
            CanReview = o.Status == LabStatus.ResultUploaded && actor.Id == o.DoctorId, ReviewComment = o.ReviewComment ?? comment
        });
    }

    // GET /Lab/Report/{id} – the only way to a file: there is no direct link to one.
    [HttpGet, Authorize(Roles = "Doctor,Patient")]
    public async Task<IActionResult> Report(string id)
    {
        var result = await _lab.GetFileAsync(User.ToRecordActor(), id);
        if (!result.Succeeded) return ShowProblem(result);
        // Sent as a download that the browser may neither reinterpret nor keep.
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "no-store";
        return File(result.Value!.Content, result.Value.ContentType, result.Value.Name);
    }

    [HttpGet, Authorize(Roles = "Doctor")]
    public async Task<IActionResult> Reviews()
    {
        var result = await _lab.GetToReviewAsync(User.ToRecordActor());
        return result.Succeeded ? View(result.Value!.Select(ToRow).ToList()) : ShowProblem(result);
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Doctor")]
    public async Task<IActionResult> Review(string id, string? comment)
    {
        var result = await _lab.ReviewAsync(User.ToRecordActor(), id, comment);
        if (result.Succeeded)
        {
            TempData["StatusMessage"] = "Result reviewed. The patient has been told.";
            return RedirectToAction(nameof(Details), new { id });
        }
        if (result.Outcome != RecordOutcome.Invalid) return ShowProblem(result);
        ModelState.AddModelError(string.Empty, result.Message!);
        return await ShowDetailsAsync(id, comment);
    }

    // ---------------------------------------------------------------- reception

    [HttpGet, Authorize(Roles = "Receptionist")]
    public async Task<IActionResult> Worklist()
    {
        var result = await _lab.GetWorklistAsync(User.ToRecordActor());
        return result.Succeeded ? View(result.Value!.Select(ToRow).ToList()) : ShowProblem(result);
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Receptionist")]
    public async Task<IActionResult> Collect(string id)
    {
        var result = await _lab.CollectAsync(User.ToRecordActor(), id);
        TempData[result.Succeeded ? "StatusMessage" : "ErrorMessage"] =
            result.Succeeded ? $"Sample of {result.Value!.PatientName} for {result.Value.TestName} collected." : result.Message;
        return RedirectToAction(nameof(Worklist));
    }

    [HttpGet, Authorize(Roles = "Receptionist")]
    public async Task<IActionResult> Upload(string id)
    {
        var result = await _lab.GetForUploadAsync(User.ToRecordActor(), id);
        return result.Succeeded ? View(new LabUploadViewModel { Id = id, Order = ToRow(result.Value!) }) : BackToWorklist(result);
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Receptionist")]
    public async Task<IActionResult> Upload(string id, IFormFile? file)
    {
        await using var content = file?.OpenReadStream();
        var result = await _lab.UploadResultAsync(User.ToRecordActor(), id, ToUpload(file, content));
        if (result.Succeeded)
        {
            TempData["StatusMessage"] = $"Result of {result.Value!.PatientName} for {result.Value.TestName} uploaded. {result.Value.DoctorName} has been told.";
            return RedirectToAction(nameof(Worklist));
        }
        var order = await _lab.GetForUploadAsync(User.ToRecordActor(), id);
        if (result.Outcome != RecordOutcome.Invalid || !order.Succeeded) return BackToWorklist(result);
        ModelState.AddModelError(string.Empty, result.Message!);
        return View(new LabUploadViewModel { Id = id, Order = ToRow(order.Value!) });
    }

    // ---------------------------------------------------------------- outside reports

    [HttpGet, Authorize(Roles = "Patient")]
    public Task<IActionResult> UploadOutside() => ShowOutsideAsync(new OutsideReportViewModel());

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Patient")]
    public async Task<IActionResult> UploadOutside(OutsideReportViewModel model, IFormFile? file)
    {
        await using var content = file?.OpenReadStream();
        var result = await _lab.UploadOutsideAsync(User.ToRecordActor(), model.DoctorId, model.Title, ToUpload(file, content));
        if (result.Succeeded)
        {
            TempData["StatusMessage"] = $"Report uploaded. {result.Value!.DoctorName} has been asked to review it.";
            return RedirectToAction(nameof(Index));
        }
        if (result.Outcome != RecordOutcome.Invalid) return ShowProblem(result);
        ModelState.AddModelError(string.Empty, result.Message!);
        return await ShowOutsideAsync(model);
    }

    private async Task<IActionResult> ShowOutsideAsync(OutsideReportViewModel model)
    {
        var doctors = await _lab.GetReviewersAsync(User.ToRecordActor());
        if (!doctors.Succeeded) return ShowProblem(doctors);
        model.Doctors = doctors.Value!;
        return View("UploadOutside", model);
    }

    // ---------------------------------------------------------------- helpers

    private static ReportUpload? ToUpload(IFormFile? file, Stream? content) =>
        file is null || content is null ? null : new ReportUpload(file.FileName, file.Length, content);

    private LabRow ToRow(LabOrder o) => new(o.Id!, _clinicTime.FormatDate(o.CreatedAt), o.PatientName, o.TestName, o.DoctorName, o.Status,
        o.Source == LabSource.Outside, o.Instructions);

    private IActionResult BackToWorklist<T>(RecordResult<T> result)
    {
        if (result.Outcome != RecordOutcome.Invalid) return ShowProblem(result);
        TempData["ErrorMessage"] = result.Message;
        return RedirectToAction(nameof(Worklist));
    }

    private IActionResult ShowProblem<T>(RecordResult<T> result)
    {
        (Response.StatusCode, ViewData["Title"]) = result.Outcome switch
        {
            RecordOutcome.NotFound => (StatusCodes.Status404NotFound, "Not found"),
            RecordOutcome.AccessDenied or RecordOutcome.NotTreatingDoctor => (StatusCodes.Status403Forbidden, "Access denied"),
            _ => (StatusCodes.Status400BadRequest, "Request could not be completed")
        };
        ViewData["BackController"] = "Lab";
        ViewData["BackLabel"] = "Back to lab tests";
        return View("RecordProblem", result.Message);
    }
}
