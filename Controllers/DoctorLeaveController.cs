using System.Globalization;
using MediTrack.Web.Models;
using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediTrack.Web.Controllers;

[Authorize]
public sealed class DoctorLeaveController : Controller
{
    private readonly IDoctorLeaveService _leave;
    private readonly IAppointmentRepository _appointments;
    private readonly IUserRepository _users;
    public DoctorLeaveController(IDoctorLeaveService leave, IAppointmentRepository appointments, IUserRepository users)
    { _leave = leave; _appointments = appointments; _users = users; }

    [HttpPost, Authorize(Roles = nameof(Role.Doctor)), ValidateAntiForgeryToken]
    public async Task<IActionResult> Day(string date)
    {
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            TempData["AvailabilityError"] = "Choose a valid leave date.";
        else
        {
            var result = await _leave.StartDayAsync(User.ToRecordActor(), day);
            TempData[result.Succeeded ? "AvailabilityMessage" : "AvailabilityError"] = result.Message;
        }
        return RedirectToAction("Index", "Availability");
    }

    [HttpPost, Authorize(Roles = nameof(Role.Doctor)), ValidateAntiForgeryToken]
    public async Task<IActionResult> Period(DateTime startLocal, DateTime endLocal)
    {
        var result = await _leave.StartPeriodAsync(User.ToRecordActor(), startLocal, endLocal);
        TempData[result.Succeeded ? "AvailabilityMessage" : "AvailabilityError"] = result.Message;
        return RedirectToAction("Index", "Availability");
    }

    [HttpPost, Authorize(Roles = nameof(Role.Doctor)), ValidateAntiForgeryToken]
    public async Task<IActionResult> WeeklySchedule(string id)
    {
        var result = await _leave.StartWeeklyScheduleAsync(User.ToRecordActor(), id);
        TempData[result.Succeeded ? "AvailabilityMessage" : "AvailabilityError"] = result.Message;
        return RedirectToAction("Index", "Availability");
    }

    [HttpGet, Authorize(Roles = nameof(Role.Patient))]
    public async Task<IActionResult> Index() => View(await _leave.GetPatientCasesAsync(User.ToRecordActor()));

    [HttpPost, Authorize(Roles = nameof(Role.Patient)), ValidateAntiForgeryToken]
    public async Task<IActionResult> Choose(string caseId, string slotId)
    {
        var result = await _leave.ChooseAlternativeAsync(User.ToRecordActor(), caseId, slotId);
        TempData[result.Succeeded ? "StatusMessage" : "ErrorMessage"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, Authorize(Roles = nameof(Role.Patient)), ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(string caseId)
    {
        var result = await _leave.CancelAffectedAppointmentAsync(User.ToRecordActor(), caseId);
        TempData[result.Succeeded ? "StatusMessage" : "ErrorMessage"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    [HttpGet, Authorize(Roles = nameof(Role.Admin))]
    public async Task<IActionResult> Admin()
    {
        var cases = await _leave.GetEscalatedCasesAsync(User.ToRecordActor());
        var rows = new List<AdminDoctorLeaveItem>();
        foreach (var item in cases)
        {
            var appointment = await _appointments.GetByIdAsync(item.AppointmentId);
            var patient = await _users.GetByIdAsync(item.PatientId);
            rows.Add(new AdminDoctorLeaveItem(item.Id!, patient?.Name ?? appointment?.PatientName ?? "Patient", patient?.Email ?? string.Empty,
                appointment?.DoctorName ?? "Doctor", appointment?.HospitalName ?? "Hospital", item.OriginalStartUtc,
                item.Reason, item.DeadlineUtc, item.EscalatedAt));
        }
        return View(rows);
    }
}
