using System.Globalization;
using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediTrack.Web.Controllers;

/// <summary>
/// F4 – Smart Doctor Search & Earliest-Slot Finder.
/// Thin controller: reads the filters, calls IDoctorSearchService (which owns every rule) and maps results to ViewModels.
/// </summary>
[Authorize(Roles = "Patient")]
public class DoctorSearchController : Controller
{
    private readonly IDoctorSearchService _search;
    private readonly ClinicTime _clinicTime;

    public DoctorSearchController(IDoctorSearchService search, ClinicTime clinicTime)
    {
        _search = search;
        _clinicTime = clinicTime;
    }

    // GET /DoctorSearch?Specialty=...&HospitalId=...&MaxFee=...&Date=yyyy-MM-dd
    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] DoctorSearchFormModel filters)
    {
        var actor = User.ToRecordActor();
        var options = await _search.GetFilterOptionsAsync(actor);
        if (!options.Succeeded)
            return ShowProblem(options);

        var model = new DoctorSearchViewModel
        {
            Filters = filters,
            Specialties = options.Value!.Specialties,
            Hospitals = options.Value.Hospitals,
            MinDate = _search.FirstSearchDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            MaxDate = _search.LastSearchDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            WindowDays = DoctorSearchService.SearchWindowDays
        };

        if (!ModelState.IsValid)
        {
            // Malformed input such as "abc" as the fee: say so instead of searching.
            model.ErrorMessage = ModelState.Values.SelectMany(v => v.Errors)
                .Select(e => string.IsNullOrWhiteSpace(e.ErrorMessage) ? "One of the filters is not valid." : e.ErrorMessage)
                .FirstOrDefault() ?? "One of the filters is not valid.";
            return View(model);
        }

        var result = await _search.SearchAsync(actor, filters.ToCriteria());
        if (result.Outcome == AppointmentOutcome.AccessDenied)
            return ShowProblem(result);
        if (!result.Succeeded)
        {
            model.ErrorMessage = result.Message;
            return View(model);
        }

        model.Results = result.Value!.Select((r, i) => ToCard(i + 1, r)).ToList();
        return View(model);
    }

    // POST /DoctorSearch/BookEarliest – one click books the earliest slot shown for that doctor.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> BookEarliest(BookEarliestFormModel form)
    {
        var back = new { form.Specialty, form.HospitalId, form.MaxFee, Date = form.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
        if (!ModelState.IsValid)
        {
            TempData["SearchError"] = "Choose a doctor's earliest slot to book.";
            return RedirectToAction(nameof(Index), back);
        }

        var result = await _search.BookEarliestAsync(User.ToRecordActor(), form.SlotId);
        if (result.Succeeded)
        {
            var booked = result.Value!;
            TempData["StatusMessage"] =
                $"Appointment booked with {booked.DoctorName} on {_clinicTime.Format(booked.StartUtc)} at {booked.HospitalName}.";
            return RedirectToAction(nameof(AppointmentController.Mine), "Appointment");
        }

        if (result.Outcome is AppointmentOutcome.AccessDenied or AppointmentOutcome.NotFound)
            return ShowProblem(result);

        // Slot just taken, blocked patient, already booked that day...: back to the (refreshed) results with the reason.
        TempData["SearchError"] = result.Message;
        return RedirectToAction(nameof(Index), back);
    }

    // ------------------------------------------------------------------ helpers

    private DoctorSearchCard ToCard(int rank, DoctorSearchResult r)
    {
        var start = _clinicTime.ToLocal(r.EarliestSlot.StartUtc);
        var end = _clinicTime.ToLocal(r.EarliestSlot.EndUtc);
        return new DoctorSearchCard(
            rank,
            r.DoctorId,
            r.Name,
            r.Specialty,
            $"৳{r.ConsultationFee.ToString("N0", CultureInfo.InvariantCulture)}",
            r.IsRated
                ? $"★ {r.RatingAverage.ToString("0.0", CultureInfo.InvariantCulture)} ({r.RatingCount} review{(r.RatingCount == 1 ? "" : "s")})"
                : "No ratings yet",
            r.IsRated,
            r.EarliestSlot.SlotId,
            start.ToString("ddd, dd MMM yyyy", CultureInfo.InvariantCulture),
            $"{start.ToString("h:mm tt", CultureInfo.InvariantCulture)} – {end.ToString("h:mm tt", CultureInfo.InvariantCulture)}",
            r.EarliestSlot.HospitalName);
    }

    /// <summary>Friendly page with the right HTTP status, as in AppointmentController.</summary>
    private IActionResult ShowProblem<T>(AppointmentResult<T> result)
    {
        var (status, title) = result.Outcome switch
        {
            AppointmentOutcome.NotFound => (StatusCodes.Status404NotFound, "Not found"),
            AppointmentOutcome.AccessDenied => (StatusCodes.Status403Forbidden, "Access denied"),
            _ => (StatusCodes.Status400BadRequest, "Request could not be completed")
        };

        Response.StatusCode = status;
        ViewData["Title"] = title;
        ViewData["BackController"] = "DoctorSearch";
        ViewData["BackLabel"] = "Back to doctor search";
        return View("RecordProblem", result.Message ?? title);
    }
}
