using System.Globalization;
using System.Security.Claims;
using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MediTrack.Web.Controllers;

[Authorize(Roles = nameof(Role.Doctor))]
public sealed class AvailabilityController : Controller
{
    private readonly IAvailabilityManagementService _management;
    private readonly IAvailabilityService _generation;
    private readonly IAvailabilityTemplateRepository _templates;
    private readonly IHospitalRepository _hospitals;
    private readonly IDoctorProfileRepository _doctors;
    private readonly IScheduleChangeService _scheduleChanges;
    private readonly TimeProvider _clock;

    public AvailabilityController(
        IAvailabilityManagementService management,
        IAvailabilityService generation,
        IAvailabilityTemplateRepository templates,
        IHospitalRepository hospitals,
        IDoctorProfileRepository doctors,
        IScheduleChangeService scheduleChanges,
        TimeProvider clock)
    {
        _management = management;
        _generation = generation;
        _templates = templates;
        _hospitals = hospitals;
        _doctors = doctors;
        _scheduleChanges = scheduleChanges;
        _clock = clock;
    }

    private string? DoctorId => User.FindFirstValue(ClaimTypes.NameIdentifier);

    public async Task<IActionResult> Index()
    {
        if (string.IsNullOrWhiteSpace(DoctorId)) return Forbid();
        var doctor = await _doctors.GetByUserIdAsync(DoctorId);
        if (doctor is null) return NotFound("Doctor profile was not found.");

        var hospitals = await _hospitals.GetActiveAsync();
        var templates = await _templates.GetByDoctorAsync(DoctorId);
        var hospitalNames = hospitals.ToDictionary(h => h.Id!, h => h.Name);

        var upcoming = await _scheduleChanges.GetUpcomingDaysAsync(User.ToRecordActor());
        var model = new AvailabilityDashboardViewModel
        {
            VerificationStatus = doctor.VerificationStatus,
            Hospitals = hospitals,
            UpcomingDays = (upcoming.Value ?? []).Select(d => new UpcomingDayItem(
                d.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                d.Date.ToString("dddd, dd MMM yyyy", CultureInfo.InvariantCulture),
                d.OpenCount, d.BookedCount, d.IsRemoved)).ToList(),
            Templates = templates.Select(t => new AvailabilityTemplateListItemViewModel
            {
                Id = t.Id!,
                HospitalName = hospitalNames.GetValueOrDefault(t.HospitalId, "Unavailable hospital"),
                DayOfWeek = t.DayOfWeek,
                StartTime = t.StartTime,
                EndTime = t.EndTime,
                SlotDurationMinutes = t.SlotDurationMinutes,
                BreakSummary = t.Breaks.Count == 0 ? "No breaks" :
                    string.Join(", ", t.Breaks.Select(b => $"{b.StartTime}–{b.EndTime}")),
                IsActive = t.IsActive
            }).ToList()
        };

        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Create()
    {
        var model = new AvailabilityTemplateEditViewModel();
        await PopulateHospitalsAsync(model);
        return View("Form", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(AvailabilityTemplateEditViewModel model)
    {
        if (string.IsNullOrWhiteSpace(DoctorId)) return Forbid();
        if (!ModelState.IsValid)
        {
            await PopulateHospitalsAsync(model);
            return View("Form", model);
        }

        try
        {
            var template = model.ToTemplate(DoctorId, _clock.GetUtcNow().UtcDateTime);
            var result = await _management.CreateAsync(DoctorId, template);
            if (!result.Succeeded)
            {
                ModelState.AddModelError(string.Empty, result.Message ?? "Could not save availability.");
                await PopulateHospitalsAsync(model);
                return View("Form", model);
            }
        }
        catch (FormatException ex)
        {
            ModelState.AddModelError(nameof(model.BreaksText), ex.Message);
            await PopulateHospitalsAsync(model);
            return View("Form", model);
        }

        TempData["AvailabilityMessage"] = "Weekly availability created successfully.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(string id)
    {
        if (string.IsNullOrWhiteSpace(DoctorId)) return Forbid();
        var template = await _templates.GetByIdAsync(id);
        if (template is null || template.DoctorId != DoctorId) return NotFound();

        var model = AvailabilityTemplateEditViewModel.FromTemplate(template);
        await PopulateHospitalsAsync(model);
        return View("Form", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(AvailabilityTemplateEditViewModel model)
    {
        if (string.IsNullOrWhiteSpace(DoctorId)) return Forbid();
        if (!ModelState.IsValid)
        {
            await PopulateHospitalsAsync(model);
            return View("Form", model);
        }

        try
        {
            var template = model.ToTemplate(DoctorId, _clock.GetUtcNow().UtcDateTime);
            var result = await _management.UpdateAsync(DoctorId, template);
            if (!result.Succeeded)
            {
                ModelState.AddModelError(string.Empty, result.Message ?? "Could not update availability.");
                await PopulateHospitalsAsync(model);
                return View("Form", model);
            }
        }
        catch (FormatException ex)
        {
            ModelState.AddModelError(nameof(model.BreaksText), ex.Message);
            await PopulateHospitalsAsync(model);
            return View("Form", model);
        }

        TempData["AvailabilityMessage"] = "Weekly availability updated successfully.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Toggle(string id, bool isActive)
    {
        if (string.IsNullOrWhiteSpace(DoctorId)) return Forbid();
        var result = await _management.SetActiveAsync(DoctorId, id, isActive);
        TempData["AvailabilityMessage"] = result.Message;
        if (!result.Succeeded) TempData["AvailabilityError"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Generate()
    {
        if (string.IsNullOrWhiteSpace(DoctorId)) return Forbid();
        var result = await _generation.GenerateSlotsAsync(DoctorId);
        TempData[result.Succeeded ? "AvailabilityMessage" : "AvailabilityError"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    // POST /Availability/RemoveDay – date is yyyy-MM-dd (clinic day). Bookings that day are cancelled and patients notified.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveDay(string date, string? returnTo)
    {
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            TempData["AvailabilityError"] = "Choose a valid day to remove.";
            return RedirectAfterChange(returnTo);
        }

        var result = await _scheduleChanges.RemoveDayAsync(User.ToRecordActor(), day);
        SetChangeMessage(result, returnTo);
        return RedirectAfterChange(returnTo);
    }

    // POST /Availability/Remove – deletes a weekly schedule and its future slots; bookings in them are cancelled.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Remove(string id)
    {
        var result = await _scheduleChanges.RemoveWeeklyScheduleAsync(User.ToRecordActor(), id);
        if (result.Outcome == ScheduleChangeOutcome.NotFound) return NotFound();
        SetChangeMessage(result, null);
        return RedirectToAction(nameof(Index));
    }

    private void SetChangeMessage(ScheduleChangeResult result, string? returnTo)
    {
        if (returnTo == "Schedule")
            TempData["StatusMessage"] = result.Message;
        else
            TempData[result.Succeeded ? "AvailabilityMessage" : "AvailabilityError"] = result.Message;
    }

    /// <summary>Only two known pages can be returned to, so the redirect can never leave the site.</summary>
    private IActionResult RedirectAfterChange(string? returnTo) => returnTo == "Schedule"
        ? RedirectToAction("Schedule", "Appointment")
        : RedirectToAction(nameof(Index));

    private async Task PopulateHospitalsAsync(AvailabilityTemplateEditViewModel model)
    {
        var hospitals = await _hospitals.GetActiveAsync();
        model.HospitalOptions = hospitals.Select(h => new SelectListItem(
            $"{h.Name} — {h.Address}", h.Id, h.Id == model.HospitalId)).ToList();
    }
}
