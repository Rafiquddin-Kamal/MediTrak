using System.Globalization;
using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;

namespace MediTrack.Web.Services;

public enum ScheduleChangeOutcome
{
    Success,
    NotFound,
    AccessDenied,
    Invalid,
    /// <summary>The database cannot run transactions (standalone MongoDB, not a replica set).</summary>
    DatabaseUnavailable
}

public sealed record ScheduleChangeResult(
    ScheduleChangeOutcome Outcome,
    int CancelledCount = 0,
    int ClosedSlotCount = 0,
    string? Message = null)
{
    public bool Succeeded => Outcome == ScheduleChangeOutcome.Success;
}

/// <summary>One upcoming clinic day of a doctor, with how many of its slots are open, booked or removed.</summary>
public sealed record ScheduleDay(DateOnly Date, int OpenCount, int BookedCount, int BlockedCount)
{
    /// <summary>Every slot of the day is Blocked: the doctor removed it.</summary>
    public bool IsRemoved => OpenCount == 0 && BookedCount == 0 && BlockedCount > 0;
}

/// <summary>Titles of appointment notifications that other parts of the app look for.</summary>
public static class AppointmentNotices
{
    public const string CancelledTitle = "Appointment cancelled";
}

/// <summary>
/// A doctor removes a day, or a whole weekly schedule, from their availability. Open slots are closed,
/// every active booking in them is cancelled (appointment and slot change together, in a transaction),
/// and each patient gets an "Appointment cancelled" notification, shown to them after they log in.
/// </summary>
public interface IScheduleChangeService
{
    /// <summary>The doctor's days from today through the booking window that have slots.</summary>
    Task<AppointmentResult<IReadOnlyList<ScheduleDay>>> GetUpcomingDaysAsync(RecordActor actor);

    /// <summary>Removes one clinic day (Asia/Dhaka): today or later. Only slots that have not started are affected.</summary>
    Task<ScheduleChangeResult> RemoveDayAsync(RecordActor actor, DateOnly date);

    /// <summary>Deletes a weekly schedule and its future slots, cancelling the bookings in them.</summary>
    Task<ScheduleChangeResult> RemoveWeeklyScheduleAsync(RecordActor actor, string templateId);
}

public sealed class ScheduleChangeService : IScheduleChangeService
{
    private readonly ISlotRepository _slots;
    private readonly IAppointmentRepository _appointments;
    private readonly IAvailabilityTemplateRepository _templates;
    private readonly INotificationService _notifications;
    private readonly IWaitlistService _waitlist;
    private readonly ClinicTime _clinicTime;
    private readonly TimeProvider _clock;
    private readonly ILogger<ScheduleChangeService> _logger;

    public ScheduleChangeService(
        ISlotRepository slots,
        IAppointmentRepository appointments,
        IAvailabilityTemplateRepository templates,
        INotificationService notifications,
        IWaitlistService waitlist,
        ClinicTime clinicTime,
        TimeProvider clock,
        ILogger<ScheduleChangeService> logger)
    {
        _slots = slots;
        _appointments = appointments;
        _templates = templates;
        _notifications = notifications;
        _waitlist = waitlist;
        _clinicTime = clinicTime;
        _clock = clock;
        _logger = logger;
    }

    private DateTime UtcNow => _clock.GetUtcNow().UtcDateTime;

    public async Task<AppointmentResult<IReadOnlyList<ScheduleDay>>> GetUpcomingDaysAsync(RecordActor actor)
    {
        if (actor.Role != Role.Doctor)
            return AppointmentResult<IReadOnlyList<ScheduleDay>>.Fail(AppointmentOutcome.AccessDenied, "Only doctors manage a schedule.");

        var now = UtcNow;
        var slots = await _slots.GetOverlappingAsync(actor.Id, now, now.AddDays(AppointmentService.BookingWindowDays));
        var days = slots
            .Where(s => s.StartUtc > now)
            .GroupBy(s => DateOnly.FromDateTime(_clinicTime.ToLocal(s.StartUtc)))
            .OrderBy(g => g.Key)
            .Select(g => new ScheduleDay(g.Key,
                g.Count(s => s.Status is SlotStatus.Open or SlotStatus.Held),
                g.Count(s => s.Status == SlotStatus.Booked),
                g.Count(s => s.Status == SlotStatus.Blocked)))
            .ToList();
        return AppointmentResult<IReadOnlyList<ScheduleDay>>.Ok(days);
    }

    public async Task<ScheduleChangeResult> RemoveDayAsync(RecordActor actor, DateOnly date)
    {
        if (actor.Role != Role.Doctor)
            return new(ScheduleChangeOutcome.AccessDenied, Message: "Only doctors can change their schedule.");

        var now = UtcNow;
        var today = DateOnly.FromDateTime(_clinicTime.ToLocal(now));
        if (date < today)
            return new(ScheduleChangeOutcome.Invalid, Message: "A day in the past cannot be removed.");

        var dayStartUtc = _clinicTime.ToUtc(date.ToDateTime(TimeOnly.MinValue));
        var dayEndUtc = _clinicTime.ToUtc(date.AddDays(1).ToDateTime(TimeOnly.MinValue));
        // Slots that have already started today are left alone; a slot at exactly midnight is included.
        var fromUtc = now > dayStartUtc ? now : dayStartUtc.AddTicks(-1);
        var label = date.ToString("dddd, dd MMM yyyy", CultureInfo.InvariantCulture);

        // 1. Close the free slots first, so nobody can book this day any more.
        var closed = (int)await _slots.BlockUnbookedAsync(actor.Id, fromUtc, dayEndUtc);

        // 2. Cancel the bookings already made, each together with its slot.
        var booked = await _appointments.GetActiveForDoctorAsync(actor.Id, fromUtc, dayEndUtc);
        var reason = $"{actor.Name} removed {label} from their schedule.";
        await _waitlist.CloseDayAsync(actor.Id, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), reason);   // F5
        var (cancelled, failure) = await CancelAllAsync(booked, reason, SlotRelease.Block, now);
        if (failure is not null)
            return failure with { ClosedSlotCount = closed };

        var message = closed == 0 && cancelled == 0
            ? $"There was nothing left to remove on {label}."
            : $"Removed {label}: {closed} open slot(s) closed" +
              (cancelled > 0 ? $", {cancelled} booking(s) cancelled and the patients notified." : ".");
        return new(ScheduleChangeOutcome.Success, cancelled, closed, message);
    }

    public async Task<ScheduleChangeResult> RemoveWeeklyScheduleAsync(RecordActor actor, string templateId)
    {
        if (actor.Role != Role.Doctor)
            return new(ScheduleChangeOutcome.AccessDenied, Message: "Only doctors can change their schedule.");
        if (!ObjectId.TryParse(templateId, out _))
            return new(ScheduleChangeOutcome.NotFound, Message: "Weekly schedule not found.");

        var template = await _templates.GetByIdAsync(templateId);
        if (template is null || template.DoctorId != actor.Id)
            return new(ScheduleChangeOutcome.NotFound, Message: "Weekly schedule not found.");

        var now = UtcNow;
        var label = $"{template.DayOfWeek} {template.StartTime}–{template.EndTime}";

        // 1. Delete the template, so it is never generated again, and its free future slots.
        await _templates.DeleteAsync(templateId, actor.Id);
        var closed = (int)await _slots.DeleteUnbookedFromTemplateAsync(templateId, now);
        await _waitlist.ReturnRemovedOffersAsync(actor.Id);   // F5: held slots were deleted too

        // 2. What is left in the future is booked: cancel those bookings and delete their slots.
        var remaining = await _slots.GetFromTemplateAsync(templateId, now);
        var booked = await _appointments.GetActiveBySlotIdsAsync(remaining.Select(s => s.Id!));
        var reason = $"{actor.Name} removed their {label} schedule.";
        var (cancelled, failure) = await CancelAllAsync(booked, reason, SlotRelease.Delete, now);
        if (failure is not null)
            return failure with { ClosedSlotCount = closed };

        return new(ScheduleChangeOutcome.Success, cancelled, closed,
            $"Removed your {label} schedule: {closed} open slot(s) deleted" +
            (cancelled > 0 ? $", {cancelled} booking(s) cancelled and the patients notified." : "."));
    }

    private async Task<(int Cancelled, ScheduleChangeResult? Failure)> CancelAllAsync(
        IEnumerable<Appointment> appointments, string reason, SlotRelease release, DateTime now)
    {
        var cancelled = 0;
        // Once a patient has checked in or entered consultation, removing the schedule must not
        // cancel an in-progress visit. F11 will later centralize these status transitions.
        foreach (var appointment in appointments.Where(a => a.StartUtc > now &&
                     a.Status is not (AppointmentStatus.CheckedIn or AppointmentStatus.InConsultation)))
        {
            var written = await _appointments.CancelAndReleaseSlotAsync(appointment, reason, release, now);
            if (written == CancelWriteResult.TransactionsUnsupported)
                return (cancelled, new ScheduleChangeResult(ScheduleChangeOutcome.DatabaseUnavailable, cancelled,
                    Message: "Bookings could not be cancelled: MongoDB transactions need a replica set (see README section 2). Free slots were closed."));
            if (written != CancelWriteResult.Cancelled)
                continue;

            cancelled++;
            await NotifyPatientAsync(appointment, reason);
        }
        return (cancelled, null);
    }

    /// <summary>The cancellation is already saved: a failed notification is logged, never reported as a failure.</summary>
    private async Task NotifyPatientAsync(Appointment appointment, string reason)
    {
        try
        {
            await _notifications.SendAsync(appointment.PatientId, NotificationCategory.Appointment, AppointmentNotices.CancelledTitle,
                $"Your appointment with {appointment.DoctorName} on {_clinicTime.Format(appointment.StartUtc)} at {appointment.HospitalName} " +
                $"has been cancelled. {reason} Please book another time.",
                "/Appointment/Book");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Appointment {AppointmentId} was cancelled, but the patient could not be notified.", appointment.Id);
        }
    }
}
