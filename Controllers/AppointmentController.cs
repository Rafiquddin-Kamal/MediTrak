using System.Globalization;
using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediTrack.Web.Controllers;

/// <summary>
/// F2 – Online Appointment Booking.
/// Thin controller: checks the role and form input, calls IAppointmentService (which owns every rule),
/// and maps the result to ViewModels. No database access and no business rules here.
/// </summary>
[Authorize(Roles = "Patient,Receptionist,Doctor")]
public class AppointmentController : Controller
{
    private readonly IAppointmentService _appointments;
    private readonly ClinicTime _clinicTime;
    private readonly TimeProvider _time;
    private readonly IVisitStatusService _visitStatus;
    private readonly IFeedbackService _feedback;

    public AppointmentController(IAppointmentService appointments, ClinicTime clinicTime, TimeProvider time, IVisitStatusService visitStatus,
        IFeedbackService feedback)
    {
        _appointments = appointments;
        _clinicTime = clinicTime;
        _time = time;
        _visitStatus = visitStatus;
        _feedback = feedback;
    }

    private DateTime UtcNow => _time.GetUtcNow().UtcDateTime;

    // GET /Appointment – each role goes to its starting page.
    [HttpGet]
    public IActionResult Index() => User.ToRecordActor().Role switch
    {
        Role.Patient => RedirectToAction(nameof(Mine)),
        Role.Receptionist => RedirectToAction(nameof(Book)),
        _ => RedirectToAction(nameof(Schedule))
    };

    // GET /Appointment/Book – Patient: choose a doctor. Receptionist: choose a patient, then a doctor.
    [HttpGet]
    [Authorize(Roles = "Patient,Receptionist")]
    public async Task<IActionResult> Book(string? patientId, string? query, string? appointmentId = null)
    {
        var actor = User.ToRecordActor();
        if (!string.IsNullOrWhiteSpace(appointmentId))
        {
            var existing = await _appointments.GetAppointmentForChangeAsync(actor, appointmentId);
            if (!existing.Succeeded) return ShowProblem(existing);
            patientId = actor.Role == Role.Receptionist ? existing.Value!.PatientId : null;
        }
        if (actor.Role == Role.Receptionist && string.IsNullOrWhiteSpace(patientId))
        {
            var search = await _appointments.SearchPatientsAsync(actor, query);
            if (!search.Succeeded)
                return ShowProblem(search);

            return View("ChoosePatient", new PatientPickerViewModel
            {
                Query = query,
                Results = search.Value!.Select(p => new PatientListItem(p.Id!, p.Name, p.Email)).ToList()
            });
        }

        var patient = await _appointments.GetPatientForBookingAsync(actor, patientId);
        if (!patient.Succeeded)
            return ShowProblem(patient);

        var doctors = await _appointments.GetBookableDoctorsAsync(actor);
        if (!doctors.Succeeded)
            return ShowProblem(doctors);

        return View(new DoctorPickerViewModel
        {
            PatientId = PatientIdFor(actor, patient.Value!),
            PatientName = patient.Value!.Name,
            RescheduleAppointmentId = appointmentId,
            Doctors = doctors.Value!.Select(d => new DoctorListItem(d.Id, d.Name, d.Specialty, Fee(d.ConsultationFee))).ToList()
        });
    }

    // GET /Appointment/Slots/{id}?patientId=... – id is the doctor's user id.
    [HttpGet]
    [Authorize(Roles = "Patient,Receptionist")]
    public async Task<IActionResult> Slots(string id, string? patientId, string? appointmentId = null)
    {
        var actor = User.ToRecordActor();
        if (!string.IsNullOrWhiteSpace(appointmentId))
        {
            var existing = await _appointments.GetAppointmentForChangeAsync(actor, appointmentId);
            if (!existing.Succeeded) return ShowProblem(existing);
            patientId = actor.Role == Role.Receptionist ? existing.Value!.PatientId : null;
        }
        var patient = await _appointments.GetPatientForBookingAsync(actor, patientId);
        if (!patient.Succeeded)
            return ShowProblem(patient);

        var result = await _appointments.GetSlotsAsync(actor, id, patientId);
        if (!result.Succeeded)
            return ShowProblem(result);

        var doctor = result.Value!.Doctor;
        var days = result.Value.Slots
            .GroupBy(s => _clinicTime.ToLocal(s.StartUtc).Date)
            .OrderBy(g => g.Key)
            .Select(g => new SlotDayGroup(
                g.Key.ToString("dddd, dd MMM yyyy", CultureInfo.InvariantCulture),
                g.Select(s => new SlotItem(s.SlotId, TimeRange(s.StartUtc, s.EndUtc), s.HospitalName, s.Availability)).ToList(),
                Appointment.ToClinicDate(g.Key)))
            .ToList();

        return View(new SlotPickerViewModel
        {
            PatientId = PatientIdFor(actor, patient.Value!),
            PatientName = patient.Value!.Name,
            RescheduleAppointmentId = appointmentId,
            DoctorId = doctor.Id,
            DoctorName = doctor.Name,
            Specialty = doctor.Specialty,
            Fee = Fee(doctor.ConsultationFee),
            WindowDays = AppointmentService.BookingWindowDays,
            Days = days
        });
    }

    // POST /Appointment/Book
    [HttpPost]
    [Authorize(Roles = "Patient,Receptionist")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Book(BookAppointmentFormModel form)
    {
        if (!ModelState.IsValid)
        {
            TempData["BookingError"] = "Choose a time slot to book.";
            return string.IsNullOrWhiteSpace(form.DoctorId)
                ? RedirectToAction(nameof(Book), new { patientId = form.PatientId })
                : RedirectToAction(nameof(Slots), new { id = form.DoctorId, patientId = form.PatientId, appointmentId = form.RescheduleAppointmentId });
        }

        var actor = User.ToRecordActor();
        var result = string.IsNullOrWhiteSpace(form.RescheduleAppointmentId)
            ? await _appointments.BookAsync(actor, form.SlotId, form.PatientId)
            : await _appointments.RescheduleAsync(actor, form.RescheduleAppointmentId, form.SlotId);
        if (result.Succeeded)
        {
            var booked = result.Value!;
            TempData["StatusMessage"] = string.IsNullOrWhiteSpace(form.RescheduleAppointmentId)
                ? $"Appointment booked with {booked.DoctorName} on {_clinicTime.Format(booked.StartUtc)} at {booked.HospitalName}."
                : $"Appointment rescheduled with {booked.DoctorName} to {_clinicTime.Format(booked.StartUtc)}. ({booked.RescheduleCount}/2 reschedules used.)";
            return RedirectToAction(nameof(Mine), new { patientId = actor.Role == Role.Receptionist ? booked.PatientId : null });
        }

        if (result.Outcome is AppointmentOutcome.AccessDenied or AppointmentOutcome.NotFound)
            return ShowProblem(result);

        // Expected booking failures (slot taken, same day, blocked...): back to the slot list with the reason.
        TempData["BookingError"] = result.Message;
        return RedirectToAction(nameof(Slots), new { id = form.DoctorId, patientId = form.PatientId, appointmentId = form.RescheduleAppointmentId });
    }

    // GET /Appointment/Mine?patientId=... – Patient: own list. Receptionist: the chosen patient's list.
    [HttpGet]
    [Authorize(Roles = "Patient,Receptionist")]
    public async Task<IActionResult> Mine(string? patientId)
    {
        var actor = User.ToRecordActor();
        if (actor.Role == Role.Receptionist && string.IsNullOrWhiteSpace(patientId))
            return RedirectToAction(nameof(Book));

        var patient = await _appointments.GetPatientForBookingAsync(actor, patientId);
        if (!patient.Succeeded)
            return ShowProblem(patient);

        var result = await _appointments.GetPatientAppointmentsAsync(actor, patientId);
        if (!result.Succeeded)
            return ShowProblem(result);

        var now = UtcNow;
        var ratings = await _feedback.GetMyRatingsAsync(actor);   // F13
        return View(new AppointmentListViewModel
        {
            PatientId = PatientIdFor(actor, patient.Value!),
            PatientName = patient.Value!.Name,
            Upcoming = result.Value!.Where(a => a.IsActive && a.EndUtc > now).OrderBy(a => a.StartUtc).Select(ToItem).ToList(),
            Past = result.Value!.Where(a => !a.IsActive || a.EndUtc <= now).OrderByDescending(a => a.StartUtc).Select(a => ToItem(a) with
            {
                CanReview = actor.Role == Role.Patient && a.Status == AppointmentStatus.Completed && !ratings.ContainsKey(a.Id!),
                MyRating = ratings.TryGetValue(a.Id!, out var rating) ? rating : null
            }).ToList()
        });
    }

    [HttpPost]
    [Authorize(Roles = "Patient,Receptionist")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(string appointmentId)
    {
        var actor = User.ToRecordActor();
        var existing = await _appointments.GetAppointmentForChangeAsync(actor, appointmentId);
        if (!existing.Succeeded) return ShowProblem(existing);
        var patientId = actor.Role == Role.Receptionist ? existing.Value!.PatientId : null;
        var result = await _appointments.CancelAsync(actor, appointmentId);
        TempData[result.Succeeded ? "StatusMessage" : "BookingError"] = result.Message ??
            (result.Succeeded ? "Appointment cancelled." : "The appointment could not be cancelled.");
        return RedirectToAction(nameof(Mine), new { patientId });
    }

    [HttpPost]
    [Authorize(Roles = "Patient")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Confirm(string appointmentId)
    {
        var result = await _visitStatus.ConfirmAsync(User.ToRecordActor(), appointmentId);
        TempData[result.Succeeded ? "StatusMessage" : "BookingError"] = result.Message;
        return RedirectToAction(nameof(Mine));
    }

    // GET /Appointment/Schedule – the signed-in doctor's appointments, today onwards.
    [HttpGet]
    [Authorize(Roles = "Doctor")]
    public async Task<IActionResult> Schedule()
    {
        var result = await _appointments.GetDoctorScheduleAsync(User.ToRecordActor());
        if (!result.Succeeded)
            return ShowProblem(result);

        var days = result.Value!
            .GroupBy(a => _clinicTime.ToLocal(a.StartUtc).Date)
            .OrderBy(g => g.Key)
            .Select(g => new ScheduleDayGroup(
                g.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                g.Key.ToString("dddd, dd MMM yyyy", CultureInfo.InvariantCulture),
                g.OrderBy(a => a.StartUtc).Select(ToItem).ToList()))
            .ToList();

        return View(new DoctorScheduleViewModel { WindowDays = AppointmentService.BookingWindowDays, Days = days });
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>The patient id to carry in links: only when a Receptionist books for someone else.</summary>
    private static string? PatientIdFor(RecordActor actor, User patient) =>
        actor.Role == Role.Receptionist ? patient.Id : null;

    private string TimeRange(DateTime startUtc, DateTime endUtc) =>
        $"{_clinicTime.ToLocal(startUtc).ToString("h:mm tt", CultureInfo.InvariantCulture)} – " +
        _clinicTime.ToLocal(endUtc).ToString("h:mm tt", CultureInfo.InvariantCulture);

    private static string Fee(decimal fee) => $"৳{fee.ToString("N0", CultureInfo.InvariantCulture)}";

    private AppointmentItem ToItem(Appointment a) => new(
        a.Id!,
        a.PatientId,
        a.DoctorName,
        a.PatientName,
        a.HospitalName,
        _clinicTime.ToLocal(a.StartUtc).ToString("ddd, dd MMM yyyy", CultureInfo.InvariantCulture),
        TimeRange(a.StartUtc, a.EndUtc),
        StatusLabel(a.Status),
        a.IsActive ? "status-active" : "status-inactive",
        a.BookedByRole == Role.Receptionist ? "Reception" : "Online",
        a.CancellationReason ?? (a.RescheduleCount > 0 ? $"Rescheduled {a.RescheduleCount}/2 times." : null),
        User.IsInRole("Patient") && a.Status == AppointmentStatus.Booked && a.StartUtc > UtcNow,
        User.IsInRole("Patient") || User.IsInRole("Receptionist") ?
            a.IsActive && (a.Status is AppointmentStatus.Booked or AppointmentStatus.Confirmed) && a.StartUtc - UtcNow > AppointmentService.ChangeCutoff : false,
        (User.IsInRole("Patient") || User.IsInRole("Receptionist")) && a.IsActive &&
            (a.Status is AppointmentStatus.Booked or AppointmentStatus.Confirmed) && a.RescheduleCount < AppointmentService.MaximumReschedules &&
            a.StartUtc - UtcNow > AppointmentService.ChangeCutoff,
        a.DoctorVerificationIssue,
        User.IsInRole("Patient") && a.Status == AppointmentStatus.Booked && a.StartUtc - UtcNow > ReminderService.ConfirmationDeadline
            ? ReminderService.ConfirmationNote(a, _clinicTime) : null);

    private static string StatusLabel(AppointmentStatus status) => status switch
    {
        AppointmentStatus.CheckedIn => "Checked in",
        AppointmentStatus.InConsultation => "In consultation",
        AppointmentStatus.NoShow => "No-show",
        _ => status.ToString()
    };

    /// <summary>Shows a friendly page with the right HTTP status for NotFound / AccessDenied / other failures.</summary>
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
        ViewData["BackController"] = "Appointment";
        ViewData["BackLabel"] = "Back to appointments";
        return View("RecordProblem", result.Message ?? title);
    }
}
