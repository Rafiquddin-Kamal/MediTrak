using System.Globalization;
using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediTrack.Web.Controllers;

/// <summary>F10 – receptionist check-in, doctor's live queue and a patient's private queue status.</summary>
[Authorize(Roles = "Receptionist,Doctor,Patient")]
public sealed class QueueController : Controller
{
    private readonly IQueueService _queue;
    private readonly ClinicTime _clinicTime;
    private readonly TimeProvider _clock;

    public QueueController(IQueueService queue, ClinicTime clinicTime, TimeProvider clock)
    {
        _queue = queue;
        _clinicTime = clinicTime;
        _clock = clock;
    }

    [HttpGet]
    public IActionResult Index() => User.ToRecordActor().Role switch
    {
        Role.Receptionist => RedirectToAction(nameof(CheckIn)),
        Role.Doctor => RedirectToAction(nameof(Doctor)),
        _ => RedirectToAction(nameof(Mine))
    };

    [HttpGet]
    [Authorize(Roles = "Receptionist")]
    public async Task<IActionResult> CheckIn(string? doctorId)
    {
        var actor = User.ToRecordActor();
        var doctors = await _queue.GetDoctorsForCheckInAsync(actor);
        if (!doctors.Succeeded) return ShowProblem(doctors);

        var model = new QueueCheckInViewModel
        {
            SelectedDoctorId = doctorId,
            Doctors = doctors.Value!.ToList()
        };
        if (!string.IsNullOrWhiteSpace(doctorId))
        {
            var appointments = await _queue.GetAppointmentsForCheckInAsync(actor, doctorId);
            if (!appointments.Succeeded) return ShowProblem(appointments);
            var queue = await _queue.GetReceptionistQueueAsync(actor, doctorId);
            if (!queue.Succeeded) return ShowProblem(queue);
            model.QueueEntries = queue.Value!.ToList();
            model.Appointments = appointments.Value!.Select(a => new QueueAppointmentItem(
                a.Id!, a.PatientName, a.DoctorName, a.HospitalName,
                $"{_clinicTime.ToLocal(a.StartUtc):h:mm tt} – {_clinicTime.ToLocal(a.EndUtc):h:mm tt}",
                a.Status.ToString())).ToList();
        }
        return View(model);
    }

    [HttpPost]
    [Authorize(Roles = "Receptionist")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CheckIn(string appointmentId, bool isEmergency = false)
    {
        var result = await _queue.CheckInAsync(User.ToRecordActor(), appointmentId, isEmergency);
        if (!result.Succeeded)
        {
            TempData["QueueError"] = result.Message;
            return RedirectToAction(nameof(CheckIn));
        }

        TempData["StatusMessage"] = $"{result.Value!.PatientName} checked in. Token number: {result.Value.TokenNumber}.";
        return RedirectToAction(nameof(CheckIn), new { doctorId = result.Value.DoctorId });
    }

    [HttpGet]
    [Authorize(Roles = "Doctor")]
    public async Task<IActionResult> Doctor()
    {
        var result = await _queue.GetDoctorQueueAsync(User.ToRecordActor());
        if (!result.Succeeded) return ShowProblem(result);

        return View(new DoctorQueueViewModel
        {
            DateLabel = _clinicTime.ToLocal(_clock.GetUtcNow().UtcDateTime).ToString("dddd, dd MMMM yyyy", CultureInfo.InvariantCulture),
            Entries = result.Value!.ToList()
        });
    }

    [HttpPost]
    [Authorize(Roles = "Doctor")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CallNext()
    {
        var result = await _queue.CallNextAsync(User.ToRecordActor());
        TempData[result.Succeeded ? "StatusMessage" : "QueueError"] =
            result.Succeeded ? $"Called {result.Value!.PatientName} (token {result.Value.TokenNumber})." : result.Message;
        return RedirectToAction(nameof(Doctor));
    }

    [HttpPost]
    [Authorize(Roles = "Doctor")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Complete(string tokenId)
    {
        var result = await _queue.CompleteAsync(User.ToRecordActor(), tokenId);
        TempData[result.Succeeded ? "StatusMessage" : "QueueError"] =
            result.Succeeded ? "Visit completed." : result.Message;
        return RedirectToAction(nameof(Doctor));
    }

    [HttpPost]
    [Authorize(Roles = "Doctor,Receptionist")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Emergency(string tokenId, bool isEmergency = true, string? doctorId = null)
    {
        var result = await _queue.SetEmergencyAsync(User.ToRecordActor(), tokenId, isEmergency);
        TempData[result.Succeeded ? "StatusMessage" : "QueueError"] =
            result.Succeeded ? (isEmergency ? "Emergency priority enabled." : "Emergency priority removed.") : result.Message;
        return User.IsInRole("Doctor")
            ? RedirectToAction(nameof(Doctor))
            : RedirectToAction(nameof(CheckIn), new { doctorId });
    }

    [HttpGet]
    [Authorize(Roles = "Patient")]
    public async Task<IActionResult> Mine()
    {
        var result = await _queue.GetPatientStatusAsync(User.ToRecordActor());
        if (!result.Succeeded) return ShowProblem(result);
        return View(new PatientQueueViewModel
        {
            Entry = result.Value,
            Message = result.Value is null ? "You do not have a queue token for today yet." : string.Empty
        });
    }

    /// <summary>Polling endpoint returns only the signed-in patient's own token and queue position.</summary>
    [HttpGet]
    [Authorize(Roles = "Patient")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Status()
    {
        var result = await _queue.GetPatientStatusAsync(User.ToRecordActor());
        if (!result.Succeeded) return ShowProblem(result);
        var entry = result.Value;
        if (entry is null)
            return Json(new
            {
                hasToken = false,
                tokenNumber = (int?)null,
                doctorName = (string?)null,
                status = (string?)null,
                isEmergency = false,
                position = (int?)null,
                estimatedWaitMinutes = (int?)null
            });

        return Json(new
        {
            hasToken = true,
            tokenNumber = (int?)entry.Token.TokenNumber,
            doctorName = entry.Token.DoctorName,
            status = entry.Token.Status.ToString(),
            isEmergency = entry.Token.IsEmergency,
            position = (int?)entry.Position,
            estimatedWaitMinutes = (int?)entry.EstimatedWaitMinutes
        });
    }

    private IActionResult ShowProblem<T>(QueueResult<T> result)
    {
        var (status, title) = result.Outcome switch
        {
            QueueOutcome.NotFound => (StatusCodes.Status404NotFound, "Not found"),
            QueueOutcome.AccessDenied => (StatusCodes.Status403Forbidden, "Access denied"),
            _ => (StatusCodes.Status400BadRequest, "Queue request could not be completed")
        };
        Response.StatusCode = status;
        ViewData["Title"] = title;
        return View("~/Views/Shared/RecordProblem.cshtml", result.Message ?? title);
    }
}
