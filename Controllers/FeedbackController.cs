using System.Globalization;
using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediTrack.Web.Controllers;

/// <summary>F13 – reviewing a visit, a doctor's reviews and admin moderation. Rules are in IFeedbackService.</summary>
[Authorize(Roles = "Patient,Doctor,Admin")]
public sealed class FeedbackController : Controller
{
    private readonly IFeedbackService _feedback;
    private readonly ClinicTime _clinicTime;

    public FeedbackController(IFeedbackService feedback, ClinicTime clinicTime)
    {
        _feedback = feedback;
        _clinicTime = clinicTime;
    }

    // GET /Feedback – the right start page for each role
    [HttpGet]
    public IActionResult Index()
    {
        var actor = User.ToRecordActor();
        return actor.Role switch
        {
            Role.Doctor => RedirectToAction(nameof(Doctor), new { id = actor.Id }),
            Role.Admin => RedirectToAction(nameof(Moderate)),
            _ => RedirectToAction("Mine", "Appointment")
        };
    }

    [HttpGet, Authorize(Roles = "Patient")]
    public Task<IActionResult> Create(string appointmentId) => ShowFormAsync(new FeedbackFormViewModel { AppointmentId = appointmentId });

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Patient")]
    public async Task<IActionResult> Create(FeedbackFormViewModel model)
    {
        var result = await _feedback.SubmitAsync(User.ToRecordActor(), model.AppointmentId, model.Rating, model.Comment);
        if (result.Succeeded)
        {
            TempData["StatusMessage"] = $"Thank you. Your review of {result.Value!.DoctorName} is saved.";
            return RedirectToAction("Mine", "Appointment");
        }
        if (result.Outcome != RecordOutcome.Invalid) return ShowProblem(result);
        ModelState.AddModelError(string.Empty, result.Message!);
        return await ShowFormAsync(model);
    }

    private async Task<IActionResult> ShowFormAsync(FeedbackFormViewModel model)
    {
        var visit = await _feedback.GetForReviewAsync(User.ToRecordActor(), model.AppointmentId);
        if (!visit.Succeeded) return ShowProblem(visit);
        model.DoctorName = visit.Value!.DoctorName;
        model.VisitDate = _clinicTime.FormatDate(visit.Value.StartUtc);
        return View("Create", model);
    }

    // GET /Feedback/Doctor/{id}?listPage=1
    [HttpGet]
    public async Task<IActionResult> Doctor(string id, int listPage = 1)
    {
        var result = await _feedback.GetForDoctorAsync(id, listPage);
        if (!result.Succeeded) return ShowProblem(result);
        var r = result.Value!;
        return View(new DoctorReviewsViewModel
        {
            DoctorId = r.DoctorId, DoctorName = r.DoctorName, IsOwn = User.ToRecordActor().Id == r.DoctorId,
            Summary = r.Count == 0 ? "No ratings yet" : $"★ {r.Average.ToString("0.0", CultureInfo.InvariantCulture)} from {r.Count} review{(r.Count == 1 ? "" : "s")}",
            Reviews = r.Reviews.Select(f => new ReviewRow(f.Rating, f.Comment, _clinicTime.FormatDate(f.CreatedAt))).ToList(),
            Page = r.Page, HasMore = r.HasMore
        });
    }

    // ---------------------------------------------------------------- admin

    [HttpGet, Authorize(Roles = "Admin")]
    public async Task<IActionResult> Moderate(bool hidden = false, int listPage = 1)
    {
        var result = await _feedback.GetForModerationAsync(User.ToRecordActor(), hidden, listPage);
        if (!result.Succeeded) return ShowProblem(result);
        return View(new ModerationViewModel
        {
            Hidden = hidden, Page = result.Value!.Page, HasMore = result.Value.HasMore,
            Reviews = result.Value.Reviews.Select(f => new ModerationRow(f.Id!, f.Rating, f.Comment, _clinicTime.FormatDate(f.CreatedAt), f.PatientName, f.DoctorName,
                f.ModeratedAt is { } at ? $"{(f.IsHidden ? "Hidden" : "Restored")} by {f.ModeratedByName}, {_clinicTime.Format(at)}. Reason for hiding: {f.HiddenReason}" : null)).ToList()
        });
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Admin")]
    public async Task<IActionResult> Hide(string id, string? reason) =>
        Moderated(await _feedback.HideAsync(User.ToRecordActor(), id, reason), "Review hidden. The average was recalculated and the patient was told.", hidden: false);

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Admin")]
    public async Task<IActionResult> Restore(string id) =>
        Moderated(await _feedback.RestoreAsync(User.ToRecordActor(), id), "Review restored. The average was recalculated.", hidden: true);

    private IActionResult Moderated(RecordResult<Feedback> result, string done, bool hidden)
    {
        if (!result.Succeeded && result.Outcome != RecordOutcome.Invalid) return ShowProblem(result);
        TempData[result.Succeeded ? "StatusMessage" : "ErrorMessage"] = result.Succeeded ? done : result.Message;
        return RedirectToAction(nameof(Moderate), new { hidden });
    }

    private IActionResult ShowProblem<T>(RecordResult<T> result)
    {
        (Response.StatusCode, ViewData["Title"]) = result.Outcome switch
        {
            RecordOutcome.NotFound => (StatusCodes.Status404NotFound, "Not found"),
            RecordOutcome.AccessDenied => (StatusCodes.Status403Forbidden, "Access denied"),
            _ => (StatusCodes.Status400BadRequest, "Request could not be completed")
        };
        ViewData["BackController"] = "Feedback";
        ViewData["BackLabel"] = "Back";
        return View("RecordProblem", result.Message);
    }
}
