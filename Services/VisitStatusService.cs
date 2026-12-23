using MediTrack.Web.Models;
using MediTrack.Web.Infrastructure;
using MediTrack.Web.Repositories;

namespace MediTrack.Web.Services;

/// <summary>F11 status lifecycle operations. All writes use conditional repository updates to reject stale transitions.</summary>
public sealed class VisitStatusService : IVisitStatusService
{
    public static readonly TimeSpan NoShowGracePeriod = TimeSpan.FromMinutes(15);
    private readonly IAppointmentRepository _appointments;
    private readonly INotificationService _notifications;
    private readonly IPatientProfileRepository _patients;
    private readonly TimeProvider _clock;
    private readonly ClinicTime _clinicTime;
    private readonly ILogger<VisitStatusService> _logger;

    public VisitStatusService(IAppointmentRepository appointments, INotificationService notifications,
        IPatientProfileRepository patients, TimeProvider clock, ClinicTime clinicTime, ILogger<VisitStatusService> logger)
    {
        _appointments = appointments;
        _notifications = notifications;
        _patients = patients;
        _clock = clock;
        _clinicTime = clinicTime;
        _logger = logger;
    }

    public async Task<VisitStatusResult> ConfirmAsync(RecordActor actor, string appointmentId)
    {
        if (actor.Role != Role.Patient) return new(VisitStatusOutcome.AccessDenied, "Only the patient can confirm this appointment.");
        var appointment = await _appointments.GetByIdAsync(appointmentId);
        if (appointment is null) return new(VisitStatusOutcome.NotFound, "Appointment not found.");
        if (appointment.PatientId != actor.Id) return new(VisitStatusOutcome.AccessDenied, "You can only confirm your own appointments.");
        var permission = VisitStatusPolicy.Evaluate(actor, appointment, AppointmentStatus.Confirmed);
        if (permission != VisitTransitionDecision.Allowed)
            return new(permission == VisitTransitionDecision.AccessDenied ? VisitStatusOutcome.AccessDenied : VisitStatusOutcome.InvalidTransition, permission == VisitTransitionDecision.AccessDenied
                ? "You are not authorized to confirm this appointment."
                : $"An appointment in {appointment.Status} status cannot be confirmed.");
        var now = _clock.GetUtcNow().UtcDateTime;
        if (appointment.StartUtc <= now) return new(VisitStatusOutcome.InvalidTransition, "An appointment can only be confirmed before it starts.");
        var changed = await _appointments.TryTransitionStatusAsync(appointmentId, AppointmentStatus.Booked, AppointmentStatus.Confirmed, true, now);
        if (!changed) return new(VisitStatusOutcome.InvalidTransition, "The appointment status changed. Refresh and try again.");
        try
        {
            await _notifications.SendAsync(appointment.DoctorId, NotificationCategory.Appointment, "Appointment confirmed",
                $"{appointment.PatientName} confirmed the appointment scheduled for {_clinicTime.Format(appointment.StartUtc)}.", "/Appointment/Schedule");
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Could not notify doctor about confirmation for {AppointmentId}.", appointmentId); }
        return new(VisitStatusOutcome.Success, "Appointment confirmed.");
    }

    public async Task<int> ProcessNoShowsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = _clock.GetUtcNow().UtcDateTime;
        var noShows = await _appointments.MarkOverdueNoShowsAsync(now - NoShowGracePeriod, now);
        foreach (var appointment in noShows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var blockedUntil = await _patients.RegisterBookingStrikeAsync(appointment.PatientId, now);
                if (blockedUntil is { } until && until > now)
                    await TrySendAsync(appointment.PatientId, "Temporary booking restriction",
                        $"Three no-shows or late cancellations within 30 days have triggered a 7-day booking restriction, ending {_clinicTime.Format(until)}.", "/Appointment/Mine", appointment.Id);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not record booking-policy strike for no-show appointment {AppointmentId}.", appointment.Id);
            }

            // Deliveries are independent: a failure for one recipient must not prevent the other.
            await TrySendAsync(appointment.PatientId, "Appointment marked as no-show",
                "You were not checked in within 15 minutes after the scheduled start time. This visit has been marked as No-show.",
                "/Appointment/Mine", appointment.Id);
            await TrySendAsync(appointment.DoctorId, "Patient marked as no-show",
                $"{appointment.PatientName}'s appointment has been marked as No-show.", "/Appointment/Schedule", appointment.Id);
        }
        return noShows.Count;
    }

    private async Task TrySendAsync(string recipientId, string title, string message, string actionUrl, string? appointmentId)
    {
        try { await _notifications.SendAsync(recipientId, NotificationCategory.Appointment, title, message, actionUrl); }
        catch (Exception ex) { _logger.LogWarning(ex, "No-show notification {Title} failed for appointment {AppointmentId}.", title, appointmentId); }
    }
}
