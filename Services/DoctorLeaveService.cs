using System.Globalization;
using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;

namespace MediTrack.Web.Services;

public sealed record LeaveAlternative(string SlotId, DateTime StartUtc, DateTime EndUtc, string HospitalName);
public sealed record PatientLeaveItem(string CaseId, string AppointmentId, string DoctorName, string HospitalName,
    DateTime OriginalStartUtc, string Reason, DateTime DeadlineUtc, bool IsEscalated, IReadOnlyList<LeaveAlternative> Alternatives);
public sealed record DoctorLeaveResult(bool Succeeded, string Message, int AffectedAppointments = 0, int ClosedSlots = 0);

public interface IDoctorLeaveService
{
    Task<DoctorLeaveResult> StartDayAsync(RecordActor actor, DateOnly date);
    Task<DoctorLeaveResult> StartPeriodAsync(RecordActor actor, DateTime startLocal, DateTime endLocal);
    Task<DoctorLeaveResult> StartWeeklyScheduleAsync(RecordActor actor, string templateId);
    Task<IReadOnlyList<PatientLeaveItem>> GetPatientCasesAsync(RecordActor actor);
    Task<IReadOnlyList<DoctorLeaveCase>> GetEscalatedCasesAsync(RecordActor actor);
    Task<DoctorLeaveResult> ChooseAlternativeAsync(RecordActor actor, string caseId, string slotId);
    Task<DoctorLeaveResult> CancelAffectedAppointmentAsync(RecordActor actor, string caseId);
    Task<int> EscalateOverdueAsync(CancellationToken cancellationToken = default);
}

/// <summary>F7 doctor leave workflow: patients choose one of three nearby slots or cancel; unresolved cases escalate after 24 hours.</summary>
public sealed class DoctorLeaveService : IDoctorLeaveService
{
    private readonly ISlotRepository _slots;
    private readonly IAppointmentRepository _appointments;
    private readonly IAvailabilityTemplateRepository _templates;
    private readonly IDoctorLeaveRepository _cases;
    private readonly IAppointmentService _booking;
    private readonly IWaitlistService _waitlist;
    private readonly IUserRepository _users;
    private readonly INotificationService _notifications;
    private readonly IHospitalRepository _hospitals;
    private readonly ClinicTime _clinicTime;
    private readonly TimeProvider _clock;
    private readonly ILogger<DoctorLeaveService> _logger;

    public DoctorLeaveService(ISlotRepository slots, IAppointmentRepository appointments, IAvailabilityTemplateRepository templates,
        IDoctorLeaveRepository cases, IAppointmentService booking, IWaitlistService waitlist, IUserRepository users,
        INotificationService notifications, IHospitalRepository hospitals, ClinicTime clinicTime, TimeProvider clock, ILogger<DoctorLeaveService> logger)
    { _slots = slots; _appointments = appointments; _templates = templates; _cases = cases; _booking = booking; _waitlist = waitlist;
      _users = users; _notifications = notifications; _hospitals = hospitals; _clinicTime = clinicTime; _clock = clock; _logger = logger; }

    private DateTime Now => _clock.GetUtcNow().UtcDateTime;

    public async Task<DoctorLeaveResult> StartDayAsync(RecordActor actor, DateOnly date)
    {
        var start = date.ToDateTime(TimeOnly.MinValue);
        var today = DateOnly.FromDateTime(_clinicTime.ToLocal(Now));
        if (date == today) start = _clinicTime.ToLocal(Now).AddTicks(1);
        var result = await StartPeriodAsync(actor, start, date.AddDays(1).ToDateTime(TimeOnly.MinValue));
        if (result.Succeeded)
            await _waitlist.CloseDayAsync(actor.Id, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), $"Dr. {actor.Name} is unavailable on {date:dddd, dd MMM yyyy}.");
        return result;
    }

    public async Task<DoctorLeaveResult> StartPeriodAsync(RecordActor actor, DateTime startLocal, DateTime endLocal)
    {
        if (actor.Role != Role.Doctor) return new(false, "Only doctors can report leave.");
        if (startLocal == default || endLocal == default) return new(false, "Choose both a leave start and end time.");
        var startUtc = _clinicTime.ToUtc(DateTime.SpecifyKind(startLocal, DateTimeKind.Unspecified));
        var endUtc = _clinicTime.ToUtc(DateTime.SpecifyKind(endLocal, DateTimeKind.Unspecified));
        var now = Now;
        if (startUtc <= now || endUtc <= startUtc || endUtc > now.AddDays(AppointmentService.BookingWindowDays + 1))
            return new(false, "Choose a future leave period within the booking window; the end must be after the start.");
        var label = $"{_clinicTime.Format(startUtc)} to {_clinicTime.Format(endUtc)}";
        var reason = $"Dr. {actor.Name} is unavailable from {label}.";
        await _cases.CreateLeavePeriodIfAbsentAsync(new DoctorLeavePeriod
        {
            DoctorId = actor.Id, StartUtc = startUtc, EndUtc = endUtc, Reason = reason, CreatedAt = now
        });
        var closed = (int)await _slots.BlockUnbookedOverlappingAsync(actor.Id, startUtc, endUtc, now);
        var affected = await _appointments.GetActiveOverlappingForDoctorAsync(actor.Id, startUtc, endUtc, now);
        var count = await CreateCasesAsync(actor, affected, reason);
        return new(true, $"Leave recorded for {label}. {closed} open slot(s) closed; {count} appointment(s) now await patient decisions.", count, closed);
    }

    public async Task<DoctorLeaveResult> StartWeeklyScheduleAsync(RecordActor actor, string templateId)
    {
        if (actor.Role != Role.Doctor) return new(false, "Only doctors can report leave.");
        if (!ObjectId.TryParse(templateId, out _)) return new(false, "Weekly schedule not found.");
        var template = await _templates.GetByIdAsync(templateId);
        if (template is null || template.DoctorId != actor.Id) return new(false, "Weekly schedule not found.");
        var now = Now;
        var slots = await _slots.GetFromTemplateAsync(templateId, now);
        var affected = await _appointments.GetActiveBySlotIdsAsync(slots.Where(s => s.Status == SlotStatus.Booked).Select(s => s.Id!));
        var closed = (int)await _slots.DeleteUnbookedFromTemplateAsync(templateId, now);
        await _waitlist.ReturnRemovedOffersAsync(actor.Id);
        var reason = $"Dr. {actor.Name} is unavailable for the {template.DayOfWeek} {template.StartTime}–{template.EndTime} clinic schedule.";
        // Create idempotent patient cases before deleting the template, so an interrupted operation can be retried.
        var count = await CreateCasesAsync(actor, affected, reason);
        await _templates.DeleteAsync(templateId, actor.Id);
        return new(true, $"Leave recorded for the weekly schedule. {closed} open slot(s) removed; {count} appointment(s) now await patient decisions.", count, closed);
    }

    private async Task<int> CreateCasesAsync(RecordActor doctor, IEnumerable<Appointment> appointments, string reason)
    {
        var now = Now; var count = 0;
        foreach (var appointment in appointments.Where(a => a.IsActive && a.StartUtc > now &&
                     a.Status is AppointmentStatus.Booked or AppointmentStatus.Confirmed))
        {
            if (string.IsNullOrWhiteSpace(appointment.Id)) continue;
            var options = await _slots.GetOpenForDoctorAsync(doctor.Id, now, now.AddDays(AppointmentService.BookingWindowDays));
            var patientAppointments = await _appointments.GetForPatientAsync(appointment.PatientId);
            var nearest = options.Where(s => s.Id != appointment.SlotId)
                .Where(s => !patientAppointments.Any(other => other.Id != appointment.Id && other.IsActive &&
                    ((other.DoctorId == doctor.Id && other.ClinicDate == Appointment.ToClinicDate(_clinicTime.ToLocal(s.StartUtc))) ||
                     (other.StartUtc < s.EndUtc && other.EndUtc > s.StartUtc))))
                .OrderBy(s => Math.Abs((s.StartUtc - appointment.StartUtc).Ticks)).Take(3).Select(s => s.Id!).ToList();
            var created = await _cases.CreateIfAbsentAsync(new DoctorLeaveCase
            {
                AppointmentId = appointment.Id, DoctorId = doctor.Id, PatientId = appointment.PatientId,
                Reason = reason, OriginalStartUtc = appointment.StartUtc, CreatedAt = now, DeadlineUtc = now.AddHours(24),
                AlternativeSlotIds = nearest, Status = DoctorLeaveCaseStatus.Pending
            });
            if (!created) continue;
            count++;
            await SafeNotifyAsync(appointment.PatientId, "Doctor unavailable — choose a new appointment",
                $"Your appointment with {appointment.DoctorName} on {_clinicTime.Format(appointment.StartUtc)} is affected. Choose one of the suggested alternatives or cancel within 24 hours. {reason}", "/DoctorLeave/Index");
        }
        return count;
    }

    public async Task<IReadOnlyList<PatientLeaveItem>> GetPatientCasesAsync(RecordActor actor)
    {
        if (actor.Role != Role.Patient) return [];
        var result = new List<PatientLeaveItem>();
        foreach (var item in await _cases.GetForPatientAsync(actor.Id))
        {
            var appointment = await _appointments.GetByIdAsync(item.AppointmentId);
            if (appointment is null || !appointment.IsActive)
            {
                await _cases.ResolveAsync(item.Id!, appointment?.Status == AppointmentStatus.Cancelled
                    ? DoctorLeaveCaseStatus.Cancelled : DoctorLeaveCaseStatus.Dismissed, Now);
                continue;
            }
            if (appointment.StartUtc != item.OriginalStartUtc)
            {
                await _cases.ResolveAsync(item.Id!, DoctorLeaveCaseStatus.Rescheduled, Now);
                continue;
            }
            if (appointment.Status is not (AppointmentStatus.Booked or AppointmentStatus.Confirmed))
            {
                await _cases.ResolveAsync(item.Id!, DoctorLeaveCaseStatus.Dismissed, Now);
                continue;
            }
            var alternatives = new List<LeaveAlternative>();
            foreach (var id in item.AlternativeSlotIds)
            {
                var slot = await _slots.GetByIdAsync(id);
                if (slot is not { Status: SlotStatus.Open } || slot.StartUtc <= Now) continue;
                var hospital = await _hospitals.GetByIdAsync(slot.HospitalId);
                alternatives.Add(new(slot.Id!, slot.StartUtc, slot.EndUtc, hospital?.Name ?? "Hospital"));
            }
            result.Add(new(item.Id!, appointment.Id!, appointment.DoctorName, appointment.HospitalName,
                item.OriginalStartUtc, item.Reason, item.DeadlineUtc, item.Status == DoctorLeaveCaseStatus.Escalated, alternatives));
        }
        return result;
    }

    public async Task<IReadOnlyList<DoctorLeaveCase>> GetEscalatedCasesAsync(RecordActor actor)
    {
        if (actor.Role != Role.Admin) return [];
        var result = new List<DoctorLeaveCase>();
        foreach (var item in await _cases.GetEscalatedAsync())
        {
            var appointment = await _appointments.GetByIdAsync(item.AppointmentId);
            if (appointment is null || !appointment.IsActive)
            {
                await _cases.ResolveAsync(item.Id!, appointment?.Status == AppointmentStatus.Cancelled
                    ? DoctorLeaveCaseStatus.Cancelled : DoctorLeaveCaseStatus.Dismissed, Now);
                continue;
            }
            if (appointment.StartUtc != item.OriginalStartUtc)
            {
                await _cases.ResolveAsync(item.Id!, DoctorLeaveCaseStatus.Rescheduled, Now);
                continue;
            }
            if (appointment.Status is not (AppointmentStatus.Booked or AppointmentStatus.Confirmed))
            {
                await _cases.ResolveAsync(item.Id!, DoctorLeaveCaseStatus.Dismissed, Now);
                continue;
            }
            result.Add(item);
        }
        return result;
    }

    public async Task<DoctorLeaveResult> ChooseAlternativeAsync(RecordActor actor, string caseId, string slotId)
    {
        if (actor.Role != Role.Patient) return new(false, "Only the affected patient can choose an alternative.");
        if (!ObjectId.TryParse(caseId, out _)) return new(false, "This leave request is no longer available.");
        var item = await _cases.GetByIdAsync(caseId);
        if (item is null || item.PatientId != actor.Id || item.Status is not (DoctorLeaveCaseStatus.Pending or DoctorLeaveCaseStatus.Escalated))
            return new(false, "This leave request is no longer available.");
        if (!item.AlternativeSlotIds.Contains(slotId)) return new(false, "Choose one of the suggested alternatives.");
        var current = await _appointments.GetByIdAsync(item.AppointmentId);
        if (current is null || !current.IsActive || current.StartUtc != item.OriginalStartUtc ||
            current.Status is not (AppointmentStatus.Booked or AppointmentStatus.Confirmed))
        {
            await _cases.ResolveAsync(caseId, current is not null && current.StartUtc != item.OriginalStartUtc
                ? DoctorLeaveCaseStatus.Rescheduled : DoctorLeaveCaseStatus.Dismissed, Now);
            return new(false, "The appointment has already changed. Refresh the page to see its current status.");
        }
        var result = await _booking.RescheduleForDoctorLeaveAsync(actor, item.AppointmentId, slotId);
        if (!result.Succeeded) return new(false, result.Message ?? "The alternative could not be booked.");
        await _cases.ResolveAsync(caseId, DoctorLeaveCaseStatus.Rescheduled, Now);
        return new(true, "Your appointment has been rescheduled successfully.");
    }

    public async Task<DoctorLeaveResult> CancelAffectedAppointmentAsync(RecordActor actor, string caseId)
    {
        if (actor.Role != Role.Patient) return new(false, "Only the affected patient can cancel this appointment.");
        if (!ObjectId.TryParse(caseId, out _)) return new(false, "This leave request is no longer available.");
        var item = await _cases.GetByIdAsync(caseId);
        if (item is null || item.PatientId != actor.Id || item.Status is not (DoctorLeaveCaseStatus.Pending or DoctorLeaveCaseStatus.Escalated))
            return new(false, "This leave request is no longer available.");
        var appointment = await _appointments.GetByIdAsync(item.AppointmentId);
        if (appointment is null || !appointment.IsActive) return new(false, "The appointment is no longer active.");
        if (appointment.StartUtc != item.OriginalStartUtc)
        {
            await _cases.ResolveAsync(caseId, DoctorLeaveCaseStatus.Rescheduled, Now);
            return new(false, "The appointment has already been rescheduled.");
        }
        if (appointment.Status is not (AppointmentStatus.Booked or AppointmentStatus.Confirmed))
        {
            await _cases.ResolveAsync(caseId, DoctorLeaveCaseStatus.Dismissed, Now);
            return new(false, "This appointment can no longer be changed.");
        }
        var written = await _appointments.CancelAndReleaseSlotAsync(appointment, "Cancelled by patient because the doctor reported leave.", SlotRelease.Block, Now);
        if (written == CancelWriteResult.TransactionsUnsupported) return new(false, "Cancellation requires MongoDB transactions; use a replica set.");
        if (written != CancelWriteResult.Cancelled) return new(false, "The appointment has already changed.");
        await _cases.ResolveAsync(caseId, DoctorLeaveCaseStatus.Cancelled, Now);
        await SafeNotifyAsync(appointment.DoctorId, "Patient cancelled affected appointment", $"{appointment.PatientName} cancelled the appointment affected by your leave.", "/Appointment/Schedule");
        return new(true, "The affected appointment has been cancelled. No late-cancellation penalty applies.");
    }

    public async Task<int> EscalateOverdueAsync(CancellationToken cancellationToken = default)
    {
        var count = 0;
        foreach (var item in await _cases.GetOverdueAsync(Now))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var appointment = await _appointments.GetByIdAsync(item.AppointmentId);
            if (appointment is null || !appointment.IsActive)
            {
                await _cases.ResolveAsync(item.Id!, appointment?.Status == AppointmentStatus.Cancelled
                    ? DoctorLeaveCaseStatus.Cancelled : DoctorLeaveCaseStatus.Dismissed, Now);
                continue;
            }
            if (appointment.StartUtc != item.OriginalStartUtc)
            {
                await _cases.ResolveAsync(item.Id!, DoctorLeaveCaseStatus.Rescheduled, Now);
                continue;
            }
            if (appointment.Status is not (AppointmentStatus.Booked or AppointmentStatus.Confirmed))
            {
                await _cases.ResolveAsync(item.Id!, DoctorLeaveCaseStatus.Dismissed, Now);
                continue;
            }
            if (!await _cases.TryEscalateAsync(item.Id!, Now)) continue;
            count++;
            var admins = await _users.SearchByRoleAsync(Role.Admin, null, 200);
            foreach (var admin in admins)
                await SafeNotifyAsync(admin.Id!, "Unresolved doctor leave requires attention",
                    $"Appointment {item.AppointmentId} for patient {item.PatientId} has had no decision for 24 hours. Please contact the patient and clinic.", "/DoctorLeave/Admin");
        }
        return count;
    }

    private async Task SafeNotifyAsync(string recipient, string title, string message, string url)
    {
        try { await _notifications.SendAsync(recipient, NotificationCategory.Appointment, title, message, url); }
        catch (Exception ex) { _logger.LogWarning(ex, "F7 notification failed for user {UserId} ({Title}).", recipient, title); }
    }
}
