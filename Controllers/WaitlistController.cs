using System.Globalization;
using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediTrack.Web.Controllers;

/// <summary>F5 – the patient's waitlist: join, see place in line, accept or decline an offer. Rules are in IWaitlistService.</summary>
[Authorize(Roles = "Patient")]
public class WaitlistController : Controller
{
    private readonly IWaitlistService _waitlist;
    private readonly ClinicTime _clinicTime;

    public WaitlistController(IWaitlistService waitlist, ClinicTime clinicTime)
    {
        _waitlist = waitlist;
        _clinicTime = clinicTime;
    }

    // GET /Waitlist
    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var result = await _waitlist.GetMineAsync(User.ToRecordActor());
        if (!result.Succeeded)
            return ShowProblem(result);

        var items = result.Value!;
        return View(new WaitlistViewModel
        {
            Offers = items.Where(i => i.CanAccept).Select(ToRow).ToList(),
            Waiting = items.Where(i => i.Entry.Status == WaitlistStatus.Waiting).OrderBy(i => i.Entry.ClinicDate).Select(ToRow).ToList(),
            Past = items.Where(i => !i.CanAccept && i.Entry.Status != WaitlistStatus.Waiting).Select(ToRow).ToList()
        });
    }

    // POST /Waitlist/Join – from the slot page of a fully booked day.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Join(string doctorId, string date)
    {
        var result = await _waitlist.JoinAsync(User.ToRecordActor(), doctorId, date);
        if (result.Outcome is AppointmentOutcome.AccessDenied or AppointmentOutcome.NotFound)
            return ShowProblem(result);
        if (!result.Succeeded)
        {
            TempData["BookingError"] = result.Message;
            return RedirectToAction("Slots", "Appointment", new { id = doctorId });
        }

        TempData["StatusMessage"] = $"You are on the waitlist for {result.Value!.DoctorName} on {DayLabel(result.Value.ClinicDate)}. We will notify you when a slot is held for you.";
        return RedirectToAction(nameof(Index));
    }

    // POST /Waitlist/Accept
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Accept(string id)
    {
        var result = await _waitlist.AcceptAsync(User.ToRecordActor(), id);
        if (result.Outcome is AppointmentOutcome.AccessDenied or AppointmentOutcome.NotFound)
            return ShowProblem(result);
        if (!result.Succeeded)
        {
            TempData["BookingError"] = result.Message;
            return RedirectToAction(nameof(Index));
        }

        var booked = result.Value!;
        TempData["StatusMessage"] = $"Appointment booked with {booked.DoctorName} on {_clinicTime.Format(booked.StartUtc)} at {booked.HospitalName}.";
        return RedirectToAction("Mine", "Appointment");
    }

    // POST /Waitlist/Leave – declines an offer or leaves the line.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Leave(string id)
    {
        var result = await _waitlist.LeaveAsync(User.ToRecordActor(), id);
        if (result.Outcome is AppointmentOutcome.AccessDenied or AppointmentOutcome.NotFound)
            return ShowProblem(result);
        TempData[result.Succeeded ? "StatusMessage" : "BookingError"] =
            result.Succeeded ? "You have left the waitlist." : result.Message;
        return RedirectToAction(nameof(Index));
    }

    // ------------------------------------------------------------------ helpers

    private WaitlistRow ToRow(WaitlistItem item)
    {
        var e = item.Entry;
        // An offer whose time is over is shown as Expired even before the worker has updated it.
        var status = e.Status == WaitlistStatus.Offered && !item.CanAccept ? WaitlistStatus.Expired : e.Status;
        return new WaitlistRow(e.Id!, e.DoctorId, e.DoctorName, DayLabel(e.ClinicDate), status.ToString(), item.Position,
            e.OfferStartUtc is { } start ? _clinicTime.Format(start) : null, e.OfferHospitalName,
            e.OfferExpiresAt is { } until ? _clinicTime.ToLocal(until).ToString("h:mm tt", CultureInfo.InvariantCulture) : null);
    }

    private static string DayLabel(string clinicDate) =>
        DateOnly.ParseExact(clinicDate, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToString("dddd, dd MMM yyyy", CultureInfo.InvariantCulture);

    private IActionResult ShowProblem<T>(AppointmentResult<T> result)
    {
        var (status, title) = result.Outcome == AppointmentOutcome.NotFound
            ? (StatusCodes.Status404NotFound, "Not found")
            : (StatusCodes.Status403Forbidden, "Access denied");
        Response.StatusCode = status;
        ViewData["Title"] = title;
        ViewData["BackController"] = "Waitlist";
        ViewData["BackLabel"] = "Back to my waitlist";
        return View("RecordProblem", result.Message ?? title);
    }
}
