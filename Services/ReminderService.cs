using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;

namespace MediTrack.Web.Services;

public interface IReminderService
{
    /// <summary>One worker pass: closes outdated reminders, sends due ones, cancels unconfirmed visits. Safe to run twice.</summary>
    Task<ReminderRun> ProcessAsync(CancellationToken cancellationToken = default);
}

public sealed record ReminderRun(int Sent, int AutoCancelled);

/// <summary>
/// F14 – every confirmation and reminder rule:
/// 1. an appointment made or moved to less than 3 hours ahead is saved as Confirmed; otherwise the patient must confirm;
/// 2. from 24 hours before the start a Booked appointment gets one reminder per start time;
/// 3. a reminded appointment that is still Booked 2 hours before the start is cancelled without a strike, and its slot
///    goes to the waitlist (F5) or reopens;
/// 4. an appointment that was never reminded is never cancelled automatically;
/// 5. while the patient is choosing an alternative for a doctor's leave (F7), neither happens;
/// 6. a reminder is closed once its appointment is confirmed, cancelled or moved.
/// </summary>
public sealed class ReminderService : IReminderService
{
    public const string ReminderTitle = "Please confirm your appointment";
    public static readonly TimeSpan ReminderLead = TimeSpan.FromHours(24);
    public static readonly TimeSpan ConfirmationNotNeededWithin = TimeSpan.FromHours(3);
    public static readonly TimeSpan ConfirmationDeadline = TimeSpan.FromHours(2);
    /// <summary>
    /// The last moment to send a reminder. A little under 3 hours, so that a booking made just over 3 hours ahead is still
    /// reminded by the next pass, while everyone keeps at least 50 minutes to answer.
    /// </summary>
    public static readonly TimeSpan LatestReminder = TimeSpan.FromMinutes(170);
    /// <summary>After this, a reminder that was claimed but not sent is tried again.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(5);

    private const string AutoCancelReason = "Cancelled automatically because the visit was not confirmed 2 hours before the start.";

    private readonly IReminderRepository _reminders;
    private readonly IAppointmentRepository _appointments;
    private readonly IDoctorLeaveRepository _leaveCases;
    private readonly INotificationService _notifications;
    private readonly IWaitlistService _waitlist;
    private readonly ClinicTime _clinicTime;
    private readonly TimeProvider _clock;
    private readonly ILogger<ReminderService> _logger;

    public ReminderService(IReminderRepository reminders, IAppointmentRepository appointments, IDoctorLeaveRepository leaveCases,
        INotificationService notifications, IWaitlistService waitlist, ClinicTime clinicTime, TimeProvider clock,
        ILogger<ReminderService> logger)
    {
        _reminders = reminders;
        _appointments = appointments;
        _leaveCases = leaveCases;
        _notifications = notifications;
        _waitlist = waitlist;
        _clinicTime = clinicTime;
        _clock = clock;
        _logger = logger;
    }

    // ------------------------------------------------------------------ rules shared with booking and rescheduling

    /// <summary>Rule 1: the status of an appointment that is booked for, or moved to, this start time now.</summary>
    public static AppointmentStatus StatusFor(DateTime startUtc, DateTime nowUtc) =>
        startUtc - nowUtc < ConfirmationNotNeededWithin ? AppointmentStatus.Confirmed : AppointmentStatus.Booked;

    /// <summary>The sentence that tells the patient whether they still have to confirm.</summary>
    public static string ConfirmationNote(Appointment appointment, ClinicTime clinicTime) =>
        appointment.Status == AppointmentStatus.Booked
            ? $"Please confirm it by {clinicTime.Format(appointment.StartUtc - ConfirmationDeadline)}, or it is cancelled automatically."
            : "It is already confirmed.";

    // ------------------------------------------------------------------ the worker pass

    public async Task<ReminderRun> ProcessAsync(CancellationToken cancellationToken = default)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        await CloseOutdatedAsync(now, cancellationToken);
        var sent = await SendDueAsync(now, cancellationToken);
        var cancelled = await CancelUnconfirmedAsync(now, cancellationToken);
        return new(sent, cancelled);
    }

    private async Task CloseOutdatedAsync(DateTime now, CancellationToken cancellationToken)
    {
        var open = await _reminders.GetOpenAsync();
        if (open.Count == 0) return;
        var appointments = (await _appointments.GetByIdsAsync(open.Select(r => r.AppointmentId))).ToDictionary(a => a.Id!);

        await ForEachAsync(open, r => r.AppointmentId, cancellationToken, async reminder =>
        {
            var appointment = appointments.GetValueOrDefault(reminder.AppointmentId);
            ReminderStatus final;
            if (appointment is null || appointment.StartUtc != reminder.StartUtc ||
                appointment.Status is AppointmentStatus.Cancelled or AppointmentStatus.NoShow)
                final = ReminderStatus.Cancelled;
            else if (appointment.Status != AppointmentStatus.Booked)
                final = ReminderStatus.Confirmed;
            else
                return false;
            await CloseAsync(reminder, final, now);
            return true;
        });
    }

    private async Task<int> SendDueAsync(DateTime now, CancellationToken cancellationToken)
    {
        var due = await _appointments.GetUnconfirmedStartingAsync(now + LatestReminder, now + ReminderLead);
        var sent = await GetSentAsync(due);
        return await ForEachAsync(due.Where(a => !sent.ContainsKey((a.Id!, a.StartUtc))), a => a.Id!, cancellationToken, async appointment =>
        {
            if (await _leaveCases.HasOpenCaseAsync(appointment.Id!, appointment.StartUtc)) return false;
            var reminder = await _reminders.TryClaimAsync(appointment, now - RetryAfter, now);
            if (reminder is null) return false;

            // If this fails, or the patient cannot receive it, the reminder stays Pending: it is retried, and
            // the appointment is not cancelled for a message nobody got.
            var notification = await _notifications.SendAsync(appointment.PatientId, NotificationCategory.Appointment, ReminderTitle,
                $"Your appointment with {appointment.DoctorName} at {appointment.HospitalName} is on {_clinicTime.Format(appointment.StartUtc)}. {ConfirmationNote(appointment, _clinicTime)}",
                "/Appointment/Mine");
            return notification is not null && await _reminders.MarkSentAsync(reminder.Id!, notification.Id, now);
        });
    }

    private async Task<int> CancelUnconfirmedAsync(DateTime now, CancellationToken cancellationToken)
    {
        var unconfirmed = await _appointments.GetUnconfirmedStartingAsync(now, now + ConfirmationDeadline);
        var sent = await GetSentAsync(unconfirmed);
        return await ForEachAsync(unconfirmed.Where(a => sent.ContainsKey((a.Id!, a.StartUtc))), a => a.Id!, cancellationToken, async appointment =>
        {
            if (await _leaveCases.HasOpenCaseAsync(appointment.Id!, appointment.StartUtc)) return false;
            var written = await _appointments.CancelAndReleaseSlotAsync(appointment, AutoCancelReason, SlotRelease.Open, now, onlyIfUnconfirmed: true);
            if (written == CancelWriteResult.TransactionsUnsupported)
                _logger.LogWarning("Appointment {AppointmentId} was not cancelled: MongoDB transactions need a replica set.", appointment.Id);
            // Otherwise the patient confirmed, cancelled or moved it a moment ago: their action wins.
            if (written != CancelWriteResult.Cancelled) return false;

            await _waitlist.AllocateFreedSlotAsync(appointment.SlotId);   // F5
            var when = _clinicTime.Format(appointment.StartUtc);
            await TryNotifyAsync(appointment, appointment.PatientId, AppointmentNotices.CancelledTitle,
                $"Your appointment with {appointment.DoctorName} on {when} was cancelled because you did not confirm it in time. This does not count as a late cancellation.",
                "/Appointment/Book");
            await TryNotifyAsync(appointment, appointment.DoctorId, "Appointment cancelled",
                $"{appointment.PatientName}'s appointment on {when} was cancelled automatically because it was not confirmed.", "/Appointment/Schedule");
            try { await CloseAsync(sent[(appointment.Id!, appointment.StartUtc)], ReminderStatus.AutoCancelled, now); }
            catch (Exception ex) { _logger.LogWarning(ex, "The reminder of cancelled appointment {AppointmentId} will be closed on the next pass.", appointment.Id); }
            return true;
        });
    }

    // ------------------------------------------------------------------ helpers

    private async Task<Dictionary<(string, DateTime), Reminder>> GetSentAsync(List<Appointment> appointments) =>
        appointments.Count == 0 ? [] :
            (await _reminders.GetForAppointmentsAsync(appointments.Select(a => a.Id!)))
                .Where(r => r.Status == ReminderStatus.Sent).ToDictionary(r => (r.AppointmentId, r.StartUtc));

    private async Task CloseAsync(Reminder reminder, ReminderStatus final, DateTime now)
    {
        if (await _reminders.CloseAsync(reminder.Id!, final, now) && reminder.NotificationId is not null)
            await _notifications.MarkAsReadAsync(reminder.PatientId, reminder.NotificationId);
    }

    /// <summary>Counts the items handled. One failing item is logged and does not stop the others.</summary>
    private async Task<int> ForEachAsync<T>(IEnumerable<T> items, Func<T, string> appointmentId, CancellationToken cancellationToken, Func<T, Task<bool>> handle)
    {
        var count = 0;
        foreach (var item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try { if (await handle(item)) count++; }
            catch (Exception ex) { _logger.LogWarning(ex, "F14 could not process appointment {AppointmentId}.", appointmentId(item)); }
        }
        return count;
    }

    private async Task TryNotifyAsync(Appointment appointment, string recipientId, string title, string message, string actionUrl)
    {
        try { await _notifications.SendAsync(recipientId, NotificationCategory.Appointment, title, message, actionUrl); }
        catch (Exception ex) { _logger.LogWarning(ex, "Notification {Title} failed for appointment {AppointmentId}.", title, appointment.Id); }
    }
}
